using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The interaction seal (owner rulings 2026-11-30, design section 1.8 of
    /// <c>docs/parsek-rewind-to-separation-design.md</c>): the moment a LATER committed
    /// mission interacts with the vessel of a Re-Fly slot (docks with it, boards it, grabs it,
    /// adopts it or flies it), or a supply route delivers to it, that slot is sealed. The other
    /// mission fixed the vessel's history at the interaction (both missions' tips lie after it,
    /// so both play as ghosts up to it), so the slot can no longer be re-flown. The rewind
    /// point's other slots stay as they were.
    ///
    /// <para>
    /// The seal is derived from the committed trees and routes on every read, and that
    /// derivation is the authority every gate reads. It is permanent: a committed tree is
    /// never removed and a claim counts even when a later Re-Fly superseded the claiming
    /// recording, so the tree half is also written into the slot tip's MergeState
    /// (<see cref="SupersedeCommit.PersistInteractionSeals"/>, at each tree commit, after a
    /// Re-Fly merge clears its marker and on load). A route seal lasts while the route exists
    /// (deleting the route re-opens the slot, the route-source rule's shape), so it is never
    /// written. The claim rule is the ghost chain walker's: a claiming branch point or a
    /// recording of a committed tree, outside the slot's own re-fly closure, that names the
    /// slot vessel (its launch, or a Parsek spawn of it) after the rewind point's UT, so a
    /// Re-Fly never hands the player a vessel the chain feed holds for a later mission.
    /// </para>
    ///
    /// <para>
    /// A kerbal of the slot's vessel who has flown again seals it too (rule 10):
    /// <c>SlotInteractionSeal.Crew.cs</c>. That claim is never written either.
    /// </para>
    /// </summary>
    internal static partial class SlotInteractionSeal
    {
        private const string Tag = "UnfinishedFlights";

        /// <summary>Classifier / log reason code for a later mission's use.</summary>
        internal const string ReasonCode = "claimedByCommittedFlight";

        /// <summary>Classifier / log reason code for a supply route delivering to the vessel.</summary>
        internal const string RouteReasonCode = "routeDeliversToVessel";

        /// <summary>Kind of a route seal.</summary>
        internal const string KindRoute = "route";

        /// <summary>The Fly button tooltip and the refused-invoke message.</summary>
        internal const string PlayerReason =
            "A later mission used this vessel - its flight is sealed";

        /// <summary>The refusal for a route seal, in the route-source refusal's style.</summary>
        internal const string RoutePlayerReason =
            "A supply route delivers to this vessel - delete the route to re-fly it";

        /// <summary>What seals a slot: a later mission's use, or a delivering route.</summary>
        // Plain data: it names nothing outside itself, so it stays off the dependency knot.
        internal sealed class SealingClaim
        {
            internal bool IsRoute => RouteId != null;
            public string ReasonCode;
            public string PlayerReason;
            public string RouteId;
            /// <summary>The kerbal who has flown again, on a crew claim; else null.</summary>
            public string CrewName;
            public string TreeId;
            public string BranchPointId;
            public string Kind;
            public double UT;
            public string ClaimantRecordingId;
            public uint Pid;
            public string SlotRecordingId;
            /// <summary>
            /// True when this claim names the slot vessel positively: both launch guids known
            /// and equal (link rows followed), or the KSP-unique pid of a genuine Parsek spawn of
            /// it. False for a pid match the guids only fail to contradict (an unknown guid on
            /// either side, every doubt seals): it still seals the slot, but is never written.
            /// </summary>
            public bool IdentityPositive;
            /// <summary>
            /// The earliest tree claim on the slot whose identity is positive (this claim when it
            /// is); null when every claim found is a doubtful pid-only match. The seal writer
            /// (<c>SupersedeCommit.PersistInteractionSeals</c>) writes only on this one.
            /// </summary>
            public SealingClaim PositiveIdentityClaim;
        }

        /// <summary>
        /// Pure: the earliest use of the slot vessel by a committed tree after
        /// <paramref name="rewindUT"/>, in either form the Re-Fly invoke hold
        /// (<see cref="ReFlyInvokeHold"/>) and the ghost chain walker read:
        /// <list type="bullet">
        ///   <item><description>a claiming branch point (Dock, Board, Undock, EVA, JointBreak;
        ///   <see cref="GhostingTriggerClassifier.IsClaimingBranchPoint"/>) whose target pid is
        ///   the slot vessel's. A dock covers a klaw grab, which stock couples the same way.
        ///   The claiming recording is the parent of a merge, the child of a split, as in the
        ///   walker.</description></item>
        ///   <item><description>a recording of the slot vessel that flies it or recovers it
        ///   after the rewind UT (<see cref="ReFlyInvokeHold.TryFirstFutureUse"/>), such as a
        ///   later mission's foreign inventory or construction adoption, which records the
        ///   adopted vessel as its own member.</description></item>
        /// </list>
        /// Identity is the slot vessel's launch or its Parsek spawn
        /// (<see cref="MatchSlotVessel"/>): a pid match unless the launch guids conclusively
        /// differ (every doubt seals; a fixture-era dock branch point carries no partner guid),
        /// or the pid a Parsek spawn of the slot vessel was given. Debris never matches. A claim
        /// stays a claim when a Re-Fly later superseded its recording (the seal is permanent).
        /// A rendezvous without contact leaves neither. A background recording the walker
        /// claims through its events is a recording of the vessel, so the second form covers
        /// it.
        /// <para>
        /// The slot's own tree (<paramref name="slotTreeId"/>) counts too, except inside the
        /// slot's own re-fly closure (design section 1.8, <see cref="BuildOwnClosure"/>): a
        /// branch point one of whose parents or whose claimant is in the closure is the slot
        /// vessel's own branch (its own EVA and Board, its own dock or undock, which the
        /// classifier's downstream-branch rules decide), and a recording in the closure, or one
        /// that starts before the rewind UT, is the vessel itself. A sibling vessel of the same
        /// mission that later docks to the slot vessel (a one-parent dock: the slot vessel was a
        /// finished leaf, not recorded beside it) seals it, as another mission's would.
        /// </para>
        /// <para>
        /// <paramref name="supersedes"/> are the rows the own closure follows to a Re-Fly fork
        /// (null reads none); <paramref name="rewindBranchPointId"/> is the rewind point's own
        /// branch point, which the closure never crosses.
        /// <paramref name="excludedRecordingIds"/> are ignored as claimants (a recording of
        /// the vessel, or a branch point whose claimant or any parent is one of them): the
        /// recordings of a Re-Fly attempt still running on the slot, which are the slot vessel
        /// itself before the merge writes the supersede row that would put them in the own
        /// closure. Null reads none.
        /// </para>
        /// </summary>
        internal static bool TryFindSealingClaim(
            double rewindUT,
            IReadOnlyList<Recording> slotVesselRecordings,
            string slotTreeId,
            IReadOnlyList<RecordingTree> committedTrees,
            IReadOnlyList<GameAction> ledgerActions,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            string rewindBranchPointId,
            ICollection<string> excludedRecordingIds,
            out SealingClaim claim)
        {
            claim = null;
            if (slotVesselRecordings == null || slotVesselRecordings.Count == 0
                || committedTrees == null
                || double.IsNaN(rewindUT) || double.IsInfinity(rewindUT))
                return false;

            ICollection<string> excluded = excludedRecordingIds != null && excludedRecordingIds.Count > 0
                ? excludedRecordingIds : null;
            SealingClaim positiveClaim = null;
            for (int t = 0; t < committedTrees.Count; t++)
            {
                RecordingTree tree = committedTrees[t];
                if (tree == null || tree.Id == null) continue;
                bool ownTree = !string.IsNullOrEmpty(slotTreeId)
                    && string.Equals(tree.Id, slotTreeId, StringComparison.Ordinal);
                // Built on the first own-tree candidate only, so a frame with none pays nothing.
                HashSet<string> ownClosure = null;
                ScanBranchPointClaims(tree, ownTree, rewindUT, slotVesselRecordings, supersedes,
                    rewindBranchPointId, excluded, ref ownClosure, ref claim, ref positiveClaim);
                ScanRecordingClaims(tree, ownTree, rewindUT, slotVesselRecordings, ledgerActions, supersedes,
                    rewindBranchPointId, excluded, ref ownClosure, ref claim, ref positiveClaim);
            }
            if (claim != null) claim.PositiveIdentityClaim = positiveClaim;
            return claim != null;
        }

        private static bool IsEarlierClaim(double ut, SealingClaim than) => than == null || ut < than.UT;

        // Keeps the two running answers of one claim walk: the earliest claim (the verdict) and
        // the earliest claim whose identity is positive (the writable one).
        private static void OfferClaim(SealingClaim found, ref SealingClaim claim, ref SealingClaim positiveClaim)
        {
            if (IsEarlierClaim(found.UT, claim)) claim = found;
            if (found.IdentityPositive && IsEarlierClaim(found.UT, positiveClaim)) positiveClaim = found;
        }

        private static HashSet<string> OwnClosureOf(
            ref HashSet<string> ownClosure, RecordingTree tree, IReadOnlyList<Recording> slotVesselRecordings,
            IReadOnlyList<RecordingSupersedeRelation> supersedes, double rewindUT, string rewindBranchPointId)
            => ownClosure ?? (ownClosure = BuildOwnClosure(
                tree, slotVesselRecordings, supersedes, rewindUT, rewindBranchPointId));

        private static void ScanBranchPointClaims(
            RecordingTree tree, bool ownTree, double rewindUT, IReadOnlyList<Recording> slotVesselRecordings,
            IReadOnlyList<RecordingSupersedeRelation> supersedes, string rewindBranchPointId,
            ICollection<string> excluded, ref HashSet<string> ownClosure,
            ref SealingClaim claim, ref SealingClaim positiveClaim)
        {
            for (int b = 0; tree.BranchPoints != null && b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (bp == null || bp.TargetVesselPersistentId == 0u) continue;
                if (!GhostingTriggerClassifier.IsClaimingBranchPoint(bp.Type)) continue;
                if (!(bp.UT > rewindUT)) continue;
                bool earlier = IsEarlierClaim(bp.UT, claim);
                if (!earlier && !IsEarlierClaim(bp.UT, positiveClaim)) continue;
                bool merge = bp.Type == BranchPointType.Dock || bp.Type == BranchPointType.Board;
                List<string> claimants = merge ? bp.ParentRecordingIds : bp.ChildRecordingIds;
                string claimant = claimants != null && claimants.Count > 0 ? claimants[0] : null;

                string claimGuid = MissionCrossTreeDock.ResolveClaimLaunchGuid(
                    tree, bp.TargetVesselPersistentId, bp.TargetVesselGuid);
                bool positive;
                Recording matched = MatchSlotVessel(
                    slotVesselRecordings, bp.TargetVesselPersistentId, claimGuid, out positive);
                if (matched == null) continue;
                if (!earlier && !positive) continue;

                if (excluded != null && IsOwnBranchPoint(bp, claimant, excluded)) continue;
                if (ownTree && IsOwnBranchPoint(bp, claimant, OwnClosureOf(ref ownClosure, tree,
                        slotVesselRecordings, supersedes, rewindUT, rewindBranchPointId)))
                    continue;

                OfferClaim(new SealingClaim
                {
                    ReasonCode = ReasonCode,
                    PlayerReason = PlayerReason,
                    TreeId = tree.Id,
                    BranchPointId = bp.Id,
                    Kind = bp.Type.ToString(),
                    UT = bp.UT,
                    ClaimantRecordingId = claimant,
                    Pid = bp.TargetVesselPersistentId,
                    SlotRecordingId = matched.RecordingId,
                    IdentityPositive = positive,
                }, ref claim, ref positiveClaim);
            }
        }

        private static void ScanRecordingClaims(
            RecordingTree tree, bool ownTree, double rewindUT, IReadOnlyList<Recording> slotVesselRecordings,
            IReadOnlyList<GameAction> ledgerActions, IReadOnlyList<RecordingSupersedeRelation> supersedes,
            string rewindBranchPointId, ICollection<string> excluded, ref HashSet<string> ownClosure,
            ref SealingClaim claim, ref SealingClaim positiveClaim)
        {
            if (tree.Recordings == null) return;
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec == null || rec.IsDebris || rec.VesselPersistentId == 0u) continue;
                if (string.IsNullOrEmpty(rec.RecordingId)) continue;
                if (excluded != null && excluded.Contains(rec.RecordingId)) continue;
                bool positive;
                Recording matched = MatchSlotVessel(
                    slotVesselRecordings, rec.VesselPersistentId, rec.RecordedVesselGuid, out positive);
                if (matched == null) continue;
                // In the slot's own tree: the vessel's own history before the separation, and
                // its own closure.
                if (ownTree
                    && (!(rec.StartUT > rewindUT)
                        || OwnClosureOf(ref ownClosure, tree, slotVesselRecordings, supersedes, rewindUT,
                            rewindBranchPointId).Contains(rec.RecordingId)))
                    continue;
                double useUT;
                string evidence;
                if (!ReFlyInvokeHold.TryFirstFutureUse(rec, ledgerActions, rewindUT, out useUT, out evidence))
                    continue;
                if (!IsEarlierClaim(useUT, claim) && !(positive && IsEarlierClaim(useUT, positiveClaim))) continue;
                OfferClaim(new SealingClaim
                {
                    ReasonCode = ReasonCode,
                    PlayerReason = PlayerReason,
                    TreeId = tree.Id,
                    BranchPointId = null,
                    Kind = evidence,
                    UT = useUT,
                    ClaimantRecordingId = rec.RecordingId,
                    Pid = rec.VesselPersistentId,
                    SlotRecordingId = matched.RecordingId,
                    IdentityPositive = positive,
                }, ref claim, ref positiveClaim);
            }
        }

        /// <summary>
        /// The slot's re-fly closure inside its own tree (design section 1.8): the slot
        /// recordings, their chain segments, every child of a branch point one of them is a
        /// parent of (the vessel's own EVA crew, switch continuations, its own dock and undock
        /// children, a staging's halves; read by parent id because a later staging overwrites
        /// <c>ChildBranchPointId</c>), and the Re-Fly fork a supersede row replaces one with,
        /// walked to a fixed point. Wider than the merge closure on purpose: everything
        /// downstream of the slot vessel is its own, so only a recording or a branch point the
        /// slot vessel never reached can seal it from inside its tree. The rewind point's own
        /// branch point, and any at or before its UT, are never crossed: a slot whose origin is
        /// the parent that flew on through the separation is a parent of that branch point,
        /// and crossing it would make the other halves the slot's own.
        /// </summary>
        internal static HashSet<string> BuildOwnClosure(
            RecordingTree tree,
            IReadOnlyList<Recording> slotVesselRecordings,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            double rewindUT,
            string rewindBranchPointId)
        {
            var closure = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            for (int i = 0; slotVesselRecordings != null && i < slotVesselRecordings.Count; i++)
                Enqueue(slotVesselRecordings[i]?.RecordingId, closure, queue);
            if (tree == null)
                return closure;

            while (queue.Count > 0)
            {
                string id = queue.Dequeue();
                Recording rec = null;
                if (tree.Recordings != null)
                    tree.Recordings.TryGetValue(id, out rec);

                if (rec != null && !string.IsNullOrEmpty(rec.ChainId) && tree.Recordings != null)
                    foreach (Recording peer in tree.Recordings.Values)
                        if (peer != null && string.Equals(peer.ChainId, rec.ChainId, StringComparison.Ordinal))
                            Enqueue(peer.RecordingId, closure, queue);

                for (int b = 0; tree.BranchPoints != null && b < tree.BranchPoints.Count; b++)
                {
                    BranchPoint bp = tree.BranchPoints[b];
                    if (bp == null || bp.ChildRecordingIds == null) continue;
                    if (!(bp.UT > rewindUT)
                        || (!string.IsNullOrEmpty(rewindBranchPointId)
                            && string.Equals(bp.Id, rewindBranchPointId, StringComparison.Ordinal)))
                        continue;
                    bool parent = (bp.ParentRecordingIds != null && bp.ParentRecordingIds.Contains(id))
                        || (rec != null && !string.IsNullOrEmpty(rec.ChildBranchPointId)
                            && string.Equals(bp.Id, rec.ChildBranchPointId, StringComparison.Ordinal));
                    if (!parent) continue;
                    for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                        Enqueue(bp.ChildRecordingIds[c], closure, queue);
                }

                for (int s = 0; supersedes != null && s < supersedes.Count; s++)
                {
                    RecordingSupersedeRelation row = supersedes[s];
                    if (row != null && string.Equals(row.OldRecordingId, id, StringComparison.Ordinal))
                        Enqueue(row.NewRecordingId, closure, queue);
                }
            }
            return closure;
        }

        private static void Enqueue(string id, HashSet<string> closure, Queue<string> queue)
        {
            if (!string.IsNullOrEmpty(id) && closure.Add(id))
                queue.Enqueue(id);
        }

        /// <summary>
        /// A branch point of the slot's own tree that the slot vessel's own closure takes part
        /// in: its claimant, or any of its parents (a merge the slot vessel was recorded into).
        /// </summary>
        private static bool IsOwnBranchPoint(BranchPoint bp, string claimant, ICollection<string> ownClosure)
        {
            if (claimant != null && ownClosure.Contains(claimant)) return true;
            if (bp.ParentRecordingIds != null)
                for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
                    if (bp.ParentRecordingIds[p] != null && ownClosure.Contains(bp.ParentRecordingIds[p]))
                        return true;
            return false;
        }

        /// <summary>
        /// The slot recording <paramref name="pid"/> names: the slot vessel's own launch (pid
        /// equal, launch guids not conclusively different, link rows followed) or a Parsek
        /// spawn of it (<see cref="VesselLaunchIdentity.CandidateMatchesRecording"/> with
        /// <c>matchSpawn</c>: a tip spawn regenerates the pid and stores the fresh one as
        /// <see cref="Recording.SpawnedVesselPersistentId"/>, so a later mission docking to
        /// the spawned station names that pid). Null when none matches. A positive match
        /// (<see cref="IsPositiveIdentityMatch"/>) is preferred over a doubtful one, and
        /// <paramref name="identityPositive"/> says which was returned.
        /// </summary>
        private static Recording MatchSlotVessel(
            IReadOnlyList<Recording> slotVesselRecordings, uint pid, string claimGuid,
            out bool identityPositive)
        {
            identityPositive = false;
            Recording doubtful = null;
            for (int i = 0; i < slotVesselRecordings.Count; i++)
            {
                Recording rec = slotVesselRecordings[i];
                if (rec == null || rec.IsDebris) continue;
                bool matched = VesselLaunchIdentity.CandidateMatchesRecording(
                        rec, pid, claimGuid, matchSource: true, matchSpawn: true)
                    || (rec.VesselPersistentId == pid
                        && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(rec.RecordedVesselGuid, claimGuid));
                if (!matched) continue;
                if (IsPositiveIdentityMatch(rec, pid, claimGuid))
                {
                    identityPositive = true;
                    return rec;
                }
                if (doubtful == null) doubtful = rec;
            }
            return doubtful;
        }

        /// <summary>
        /// Pure: whether a match of <paramref name="pid"/> / <paramref name="claimGuid"/> to
        /// <paramref name="rec"/> is positive rather than only not contradicted: the pid of a
        /// genuine Parsek spawn of it (KSP-unique, not an adoption stamp that reuses the
        /// craft-baked pid), or both launch guids known and naming the same identity (equal, or
        /// joined by a link row). A craft-baked pid with an unknown guid on either side is not.
        /// </summary>
        internal static bool IsPositiveIdentityMatch(Recording rec, uint pid, string claimGuid)
        {
            if (rec == null || pid == 0u) return false;
            uint spawned = rec.SpawnedVesselPersistentId;
            if (spawned != 0u && spawned == pid && spawned != rec.VesselPersistentId) return true;
            return VesselLaunchIdentity.GuidsPositivelySameIdentity(rec.RecordedVesselGuid, claimGuid);
        }

        /// <summary>
        /// Pure (owner ruling 2026-11-30, Q2): the first route of <paramref name="routes"/>
        /// with a stop that delivers (a resource or stored-part manifest) to the slot vessel:
        /// endpoint pid equal, launch guids not conclusively different.
        /// </summary>
        internal static bool TryFindDeliveringRoute(
            IReadOnlyList<Recording> slotVesselRecordings,
            IReadOnlyList<Logistics.Route> routes,
            out SealingClaim claim)
        {
            claim = null;
            if (slotVesselRecordings == null || slotVesselRecordings.Count == 0 || routes == null)
                return false;
            for (int r = 0; r < routes.Count; r++)
            {
                Logistics.Route route = routes[r];
                if (route?.Stops == null) continue;
                for (int s = 0; s < route.Stops.Count; s++)
                {
                    Logistics.RouteStop stop = route.Stops[s];
                    if (stop == null || !StopDelivers(stop)) continue;
                    uint pid = stop.Endpoint.VesselPersistentId;
                    if (pid == 0u) continue;
                    bool positive;
                    Recording matched = MatchSlotVessel(
                        slotVesselRecordings, pid, stop.Endpoint.LaunchGuid, out positive);
                    if (matched == null) continue;
                    claim = new SealingClaim
                    {
                        ReasonCode = RouteReasonCode,
                        PlayerReason = RoutePlayerReason,
                        Kind = KindRoute,
                        RouteId = route.Id ?? string.Empty,
                        UT = double.NaN,
                        Pid = pid,
                        SlotRecordingId = matched.RecordingId,
                        IdentityPositive = positive,
                    };
                    return true;
                }
            }
            return false;
        }

        private static bool StopDelivers(Logistics.RouteStop stop)
        {
            if (stop.DeliveryManifest != null)
                foreach (KeyValuePair<string, double> kv in stop.DeliveryManifest)
                    if (kv.Value > 0.0) return true;
            return stop.InventoryDeliveryManifest != null && stop.InventoryDeliveryManifest.Count > 0;
        }

        /// <summary>
        /// The live seal of one slot. The slot vessel is the slot's origin recording, its
        /// current effective tip and <paramref name="subject"/> (the recording a classifier
        /// asks about), looked up in <paramref name="treeContext"/> first (a tree being
        /// committed, which also stands in for the committed copy of its id), then in the
        /// committed store. The slot's own tree is that tree; inside it only the slot's own
        /// re-fly closure is exempt (see <see cref="TryFindSealingClaim"/>).
        /// A later mission's use is read first (deleting a route would not re-open that slot),
        /// then a later flight of one of its kerbals, then the committed and dormant routes. Logs the verdict once per change, building
        /// the line only then (the Unfinished Flights group reads this every frame). With no
        /// <paramref name="treeContext"/> the committed-tree verdict is cached
        /// (<see cref="TryGetCachedTreeClaim"/>); the route arm is always read live.
        /// </summary>
        internal static bool IsSlotSealed(
            RewindPoint rp, ChildSlot slot, Recording subject, RecordingTree treeContext,
            out SealingClaim claim)
        {
            return EvaluateSlotSeal(rp, slot, subject, treeContext, null,
                writableOnly: false, logVerdict: true, out claim);
        }

        /// <summary>
        /// The seal of the slot a live Re-Fly session runs on (design section 1.8 rule 3),
        /// read at its merge: the committed trees and routes as the start gate reads them,
        /// ignoring every claim made by the attempt's own recordings
        /// (<paramref name="attemptRecordingIds"/>; before the merge writes its supersede row
        /// the attempt is not yet in the slot's own closure). Not cached, not logged here (the
        /// merge check logs its refusal).
        /// </summary>
        internal static bool IsSessionSlotSealed(
            RewindPoint rp, ChildSlot slot, ICollection<string> attemptRecordingIds,
            out SealingClaim claim)
        {
            return EvaluateSlotSeal(rp, slot, null, null,
                attemptRecordingIds ?? (ICollection<string>)Array.Empty<string>(),
                writableOnly: false, logVerdict: false, out claim);
        }

        /// <summary>
        /// The use of the slot's vessel only (no route, no crew claim): what the persist pass
        /// writes into the slot tip's MergeState, because a tree claim is permanent while a route
        /// seal lifts when the route is deleted, and a crew claim is computed only. Cached like <see cref="IsSlotSealed"/>; not logged
        /// here (the persist pass logs each flip).
        /// </summary>
        internal static bool TryFindCommittedTreeClaim(
            RewindPoint rp, ChildSlot slot, out SealingClaim claim)
        {
            return EvaluateSlotSeal(rp, slot, null, null, null,
                writableOnly: true, logVerdict: false, out claim);
        }

        private static bool EvaluateSlotSeal(
            RewindPoint rp, ChildSlot slot, Recording subject, RecordingTree treeContext,
            ICollection<string> excludedRecordingIds, bool writableOnly, bool logVerdict,
            out SealingClaim claim)
        {
            claim = null;
            if (rp == null || slot == null)
                return false;

            IReadOnlyList<RecordingSupersedeRelation> supersedes = EffectiveState.CurrentSupersedesOrEmpty();

            // The committed-tree verdict is the expensive part (the own closure walk); it
            // depends only on committed state, so it is cached unless the read carries a tree
            // being committed or an exclusion set, which no version covers.
            bool cacheable = treeContext == null && excludedRecordingIds == null;
            var key = new ClaimCacheKey(rp.RewindPointId, slot.SlotIndex,
                subject?.RecordingId, slot.OriginChildRecordingId);
            List<Recording> slotRecordings = null;
            SealingClaim treeClaim, crewClaim;
            bool noSlotVessel;
            if (!(cacheable && TryGetCachedTreeClaim(key, out treeClaim, out crewClaim, out noSlotVessel)))
            {
                slotRecordings = BuildSlotRecordings(slot, subject, treeContext, supersedes);
                noSlotVessel = slotRecordings.Count == 0;
                treeClaim = null;
                crewClaim = null;
                if (!noSlotVessel)
                {
                    string slotTreeId = ResolveSlotTreeId(subject, treeContext, slotRecordings);
                    IReadOnlyList<RecordingTree> trees =
                        TreesWithContext(RecordingStore.CommittedTrees, treeContext);
                    SealingClaim found;
                    if (TryFindSealingClaim(
                            rp.UT, slotRecordings, slotTreeId,
                            trees,
                            EffectiveState.ComputeELS(),
                            supersedes,
                            rp.BranchPointId,
                            excludedRecordingIds,
                            out found))
                        treeClaim = found;
                    else if (TryFindCrewClaim(
                            rp.UT, slotRecordings, slot.OriginChildRecordingId, slotTreeId, trees,
                            supersedes, rp.BranchPointId, excludedRecordingIds, CurrentFliers, out found))
                        crewClaim = found;
                }
                if (cacheable)
                    StoreCachedTreeClaim(key, treeClaim, crewClaim, noSlotVessel);
            }
            if (noSlotVessel)
                return false;

            claim = treeClaim ?? (writableOnly ? null : crewClaim);
            if (claim == null && !writableOnly
                && (HasRoutes(Logistics.RouteStore.CommittedRoutes) || HasRoutes(Logistics.RouteStore.DormantRoutes)))
            {
                if (slotRecordings == null)
                    slotRecordings = BuildSlotRecordings(slot, subject, treeContext, supersedes);
                if (!TryFindDeliveringRoute(slotRecordings, Logistics.RouteStore.CommittedRoutes, out claim))
                    TryFindDeliveringRoute(slotRecordings, Logistics.RouteStore.DormantRoutes, out claim);
            }
            bool sealedNow = claim != null;

            if (logVerdict)
            {
                var ic = CultureInfo.InvariantCulture;
                string slotKey = (rp.RewindPointId ?? "<no-id>") + "|" + slot.SlotIndex.ToString(ic);
                SealingClaim logged = claim;
                ParsekLog.VerboseOnChangeComposed(Tag,
                    ParsekLog.ComposeKey(Tag, "interaction-seal|" + slotKey),
                    sealedNow
                        ? "sealed|" + logged.Kind + "|" + (logged.TreeId ?? logged.RouteId) + "|"
                            + (logged.BranchPointId ?? logged.ClaimantRecordingId)
                        : "open",
                    new SealLogState { RpId = rp.RewindPointId, SlotIndex = slot.SlotIndex, Claim = logged },
                    st => FormatSealLine(st));
            }
            return sealedNow;
        }

        private static bool HasRoutes(IReadOnlyList<Logistics.Route> routes)
            => routes != null && routes.Count > 0;

        private static List<Recording> BuildSlotRecordings(
            ChildSlot slot, Recording subject, RecordingTree treeContext,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var slotRecordings = new List<Recording>(3);
            AddSlotRecording(slotRecordings, subject);
            AddSlotRecording(slotRecordings, Lookup(slot.OriginChildRecordingId, treeContext));
            string tipId = slot.EffectiveRecordingId(supersedes);
            if (!string.IsNullOrEmpty(tipId))
                AddSlotRecording(slotRecordings, Lookup(tipId, treeContext));
            return slotRecordings;
        }

        private static string ResolveSlotTreeId(
            Recording subject, RecordingTree treeContext, List<Recording> slotRecordings)
        {
            return treeContext != null
                && (subject == null || string.Equals(subject.TreeId, treeContext.Id, StringComparison.Ordinal)
                    || (treeContext.Recordings != null && treeContext.Recordings.ContainsKey(subject.RecordingId ?? "")))
                ? treeContext.Id
                : slotRecordings[0].TreeId;
        }

        // ---------------------------------------------------------------- verdict cache

        // The committed-tree verdict per (rewind point, slot, subject, origin). Rebuilt when
        // anything it reads can have changed: the committed recordings and trees
        // (RecordingStore.StateVersion, plus the tree count, since a tree whose recordings
        // were all committed already is appended without a bump), the supersede rows (the
        // slot tip and the own closure's fork hop), the ledger and its tombstones (the
        // recovery evidence), and the launch-identity link rows (a spawn re-keys a vessel).
        // The route arm has no version and is read live.
        private struct ClaimCacheKey : IEquatable<ClaimCacheKey>
        {
            private readonly string rpId;
            private readonly int slotIndex;
            private readonly string subjectId;
            private readonly string originId;

            internal ClaimCacheKey(string rpId, int slotIndex, string subjectId, string originId)
            {
                this.rpId = rpId;
                this.slotIndex = slotIndex;
                this.subjectId = subjectId;
                this.originId = originId;
            }

            public bool Equals(ClaimCacheKey other)
                => slotIndex == other.slotIndex
                    && string.Equals(rpId, other.rpId, StringComparison.Ordinal)
                    && string.Equals(subjectId, other.subjectId, StringComparison.Ordinal)
                    && string.Equals(originId, other.originId, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is ClaimCacheKey k && Equals(k);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = slotIndex;
                    h = h * 31 + (rpId != null ? StringComparer.Ordinal.GetHashCode(rpId) : 0);
                    h = h * 31 + (subjectId != null ? StringComparer.Ordinal.GetHashCode(subjectId) : 0);
                    h = h * 31 + (originId != null ? StringComparer.Ordinal.GetHashCode(originId) : 0);
                    return h;
                }
            }
        }

        private struct ClaimCacheEntry
        {
            public SealingClaim Claim;
            public SealingClaim CrewClaim;
            public bool NoSlotVessel;
        }

        private static readonly Dictionary<ClaimCacheKey, ClaimCacheEntry> treeClaimCache
            = new Dictionary<ClaimCacheKey, ClaimCacheEntry>();
        private static object cacheScenarioIdentity;
        private static int cacheStoreVersion = int.MinValue;
        private static int cacheTreeCount = int.MinValue;
        private static int cacheSupersedeVersion = int.MinValue;
        private static int cacheLedgerVersion = int.MinValue;
        private static int cacheTombstoneVersion = int.MinValue;
        private static int cacheLinkVersion = int.MinValue;

        /// <summary>Cache reads answered from the cache (tests).</summary>
        internal static int CacheHitsForTesting;
        /// <summary>Committed-tree verdicts computed (tests).</summary>
        internal static int CacheMissesForTesting;

        /// <summary>Drops the verdict cache and its counters (tests;
        /// <see cref="EffectiveState.ResetCachesForTesting"/> calls it).</summary>
        internal static void ResetCacheForTesting()
        {
            treeClaimCache.Clear();
            fliersCache.Clear();
            cacheScenarioIdentity = null;
            cacheStoreVersion = int.MinValue;
            cacheTreeCount = int.MinValue;
            cacheSupersedeVersion = int.MinValue;
            cacheLedgerVersion = int.MinValue;
            cacheTombstoneVersion = int.MinValue;
            cacheLinkVersion = int.MinValue;
            CacheHitsForTesting = 0;
            CacheMissesForTesting = 0;
        }

        private static void EnsureCacheCurrent()
        {
            object scenario = EffectiveState.CurrentScenarioIdentity();
            int storeVersion = RecordingStore.StateVersion;
            int treeCount = RecordingStore.CommittedTrees?.Count ?? 0;
            int supersedeVersion = EffectiveState.CurrentSupersedeStateVersion();
            int ledgerVersion = Ledger.StateVersion;
            int tombstoneVersion = EffectiveState.CurrentTombstoneStateVersion();
            int linkVersion = VesselLaunchIdentity.LinkRowsVersion;
            if (ReferenceEquals(cacheScenarioIdentity, scenario)
                && cacheStoreVersion == storeVersion
                && cacheTreeCount == treeCount
                && cacheSupersedeVersion == supersedeVersion
                && cacheLedgerVersion == ledgerVersion
                && cacheTombstoneVersion == tombstoneVersion
                && cacheLinkVersion == linkVersion)
                return;
            treeClaimCache.Clear();
            fliersCache.Clear();
            cacheScenarioIdentity = scenario;
            cacheStoreVersion = storeVersion;
            cacheTreeCount = treeCount;
            cacheSupersedeVersion = supersedeVersion;
            cacheLedgerVersion = ledgerVersion;
            cacheTombstoneVersion = tombstoneVersion;
            cacheLinkVersion = linkVersion;
        }

        private static bool TryGetCachedTreeClaim(
            ClaimCacheKey key, out SealingClaim claim, out SealingClaim crewClaim, out bool noSlotVessel)
        {
            EnsureCacheCurrent();
            ClaimCacheEntry entry;
            if (treeClaimCache.TryGetValue(key, out entry))
            {
                CacheHitsForTesting++;
                claim = entry.Claim;
                crewClaim = entry.CrewClaim;
                noSlotVessel = entry.NoSlotVessel;
                return true;
            }
            claim = null;
            crewClaim = null;
            noSlotVessel = false;
            return false;
        }

        private static void StoreCachedTreeClaim(
            ClaimCacheKey key, SealingClaim claim, SealingClaim crewClaim, bool noSlotVessel)
        {
            CacheMissesForTesting++;
            treeClaimCache[key] = new ClaimCacheEntry
            {
                Claim = claim, CrewClaim = crewClaim, NoSlotVessel = noSlotVessel
            };
        }

        // Plain data, like SealingClaim, so it stays off the dependency knot.
        private struct SealLogState
        {
            public string RpId;
            public int SlotIndex;
            public SealingClaim Claim;
        }

        private static string FormatSealLine(SealLogState st)
        {
            var ic = CultureInfo.InvariantCulture;
            string rpId = st.RpId ?? "<no-id>";
            SealingClaim claim = st.Claim;
            if (claim != null && claim.IsRoute)
                return string.Format(ic,
                    "Interaction seal: rp={0} slot={1} sealed by route={2} delivering to pid={3} slotRec={4}",
                    rpId, st.SlotIndex, claim.RouteId ?? "<no-id>", claim.Pid, claim.SlotRecordingId);
            if (claim != null && claim.CrewName != null)
                return string.Format(ic,
                    "Interaction seal: rp={0} slot={1} sealed by crew='{2}' tree={3} ut={4} " +
                    "claimant={5} slotRec={6} (that kerbal has flown again since)",
                    rpId, st.SlotIndex, claim.CrewName, claim.TreeId, claim.UT.ToString("F1", ic),
                    claim.ClaimantRecordingId, claim.SlotRecordingId);
            if (claim != null)
                return string.Format(ic,
                    "Interaction seal: rp={0} slot={1} sealed by tree={2} kind={3} bp={4} ut={5} " +
                    "claimant={6} pid={7} slotRec={8} (a later mission used this vessel)",
                    rpId, st.SlotIndex, claim.TreeId, claim.Kind,
                    claim.BranchPointId ?? "<none>", claim.UT.ToString("F1", ic),
                    claim.ClaimantRecordingId ?? "<none>", claim.Pid, claim.SlotRecordingId);
            return string.Format(ic,
                "Interaction seal: rp={0} slot={1} open (no later mission uses its vessel or its crew)",
                rpId, st.SlotIndex);
        }

        /// <summary>
        /// The committed trees with <paramref name="treeContext"/> (a tree being committed) in
        /// place of the committed copy of its id, or appended when it has none. The committed
        /// list itself when there is no context, so the per-frame read allocates nothing here.
        /// </summary>
        private static IReadOnlyList<RecordingTree> TreesWithContext(
            List<RecordingTree> committed, RecordingTree treeContext)
        {
            if (treeContext == null || string.IsNullOrEmpty(treeContext.Id))
                return committed;
            var trees = new List<RecordingTree>((committed?.Count ?? 0) + 1);
            bool replaced = false;
            for (int i = 0; committed != null && i < committed.Count; i++)
            {
                RecordingTree t = committed[i];
                if (t != null && string.Equals(t.Id, treeContext.Id, StringComparison.Ordinal))
                {
                    if (!replaced) trees.Add(treeContext);
                    replaced = true;
                    continue;
                }
                trees.Add(t);
            }
            if (!replaced) trees.Add(treeContext);
            return trees;
        }

        private static void AddSlotRecording(List<Recording> list, Recording rec)
        {
            if (rec == null) return;
            for (int i = 0; i < list.Count; i++)
                if (ReferenceEquals(list[i], rec)
                    || string.Equals(list[i].RecordingId, rec.RecordingId, StringComparison.Ordinal))
                    return;
            list.Add(rec);
        }

        private static Recording Lookup(string recordingId, RecordingTree treeContext)
        {
            if (string.IsNullOrEmpty(recordingId)) return null;
            Recording rec;
            if (treeContext?.Recordings != null
                && treeContext.Recordings.TryGetValue(recordingId, out rec) && rec != null)
                return rec;
            return EffectiveState.FindCommittedRecordingByIdRaw(recordingId);
        }
    }
}
