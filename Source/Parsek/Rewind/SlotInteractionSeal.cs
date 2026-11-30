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
    /// The seal is derived from the committed trees and routes on every read, never written
    /// into the slot's MergeState, and it is permanent: a committed tree is never removed and a
    /// claim counts even when a later Re-Fly superseded the claiming recording. A route seal
    /// lasts while the route exists (deleting the route re-opens the slot, the route-source
    /// rule's shape). The claim rule is the ghost chain walker's: a claiming branch point or a
    /// recording of ANOTHER committed tree whose pid is the slot vessel's and whose launch guid
    /// does not conclusively differ from it, after the rewind point's UT, so a Re-Fly never
    /// hands the player a vessel the chain feed holds for a later mission.
    /// </para>
    /// </summary>
    internal static class SlotInteractionSeal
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
            public string TreeId;
            public string BranchPointId;
            public string Kind;
            public double UT;
            public string ClaimantRecordingId;
            public uint Pid;
            public string SlotRecordingId;
        }

        /// <summary>
        /// Pure: the earliest use of the slot vessel by a committed tree other than
        /// <paramref name="slotTreeId"/> after <paramref name="rewindUT"/>, in either form the
        /// Re-Fly invoke hold (<see cref="ReFlyInvokeHold"/>) and the ghost chain walker read:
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
        /// Identity is a pid match unless the launch guids conclusively differ (every doubt
        /// seals; a fixture-era dock branch point carries no partner guid). Debris never
        /// matches. A claim stays a claim when a Re-Fly later superseded its recording (the
        /// seal is permanent). A rendezvous without contact leaves neither. A background
        /// recording the walker claims through its events is a recording of the vessel, so
        /// the second form covers it.
        /// </summary>
        internal static bool TryFindSealingClaim(
            double rewindUT,
            IReadOnlyList<Recording> slotVesselRecordings,
            string slotTreeId,
            IReadOnlyList<RecordingTree> committedTrees,
            IReadOnlyList<GameAction> ledgerActions,
            out SealingClaim claim)
        {
            claim = null;
            if (slotVesselRecordings == null || slotVesselRecordings.Count == 0
                || committedTrees == null
                || double.IsNaN(rewindUT) || double.IsInfinity(rewindUT))
                return false;

            for (int t = 0; t < committedTrees.Count; t++)
            {
                RecordingTree tree = committedTrees[t];
                if (tree == null || tree.Id == null) continue;
                if (!string.IsNullOrEmpty(slotTreeId)
                    && string.Equals(tree.Id, slotTreeId, StringComparison.Ordinal))
                    continue;

                for (int b = 0; tree.BranchPoints != null && b < tree.BranchPoints.Count; b++)
                {
                    BranchPoint bp = tree.BranchPoints[b];
                    if (bp == null || bp.TargetVesselPersistentId == 0u) continue;
                    if (!GhostingTriggerClassifier.IsClaimingBranchPoint(bp.Type)) continue;
                    if (!(bp.UT > rewindUT)) continue;
                    if (claim != null && !(bp.UT < claim.UT)) continue;
                    bool merge = bp.Type == BranchPointType.Dock || bp.Type == BranchPointType.Board;
                    List<string> claimants = merge ? bp.ParentRecordingIds : bp.ChildRecordingIds;
                    string claimant = claimants != null && claimants.Count > 0 ? claimants[0] : null;

                    string claimGuid = MissionCrossTreeDock.ResolveClaimLaunchGuid(
                        tree, bp.TargetVesselPersistentId, bp.TargetVesselGuid);
                    Recording matched = MatchSlotVessel(
                        slotVesselRecordings, bp.TargetVesselPersistentId, claimGuid);
                    if (matched == null) continue;

                    claim = new SealingClaim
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
                    };
                }

                if (tree.Recordings == null) continue;
                foreach (Recording rec in tree.Recordings.Values)
                {
                    if (rec == null || rec.IsDebris || rec.VesselPersistentId == 0u) continue;
                    if (string.IsNullOrEmpty(rec.RecordingId)) continue;
                    Recording matched = MatchSlotVessel(
                        slotVesselRecordings, rec.VesselPersistentId, rec.RecordedVesselGuid);
                    if (matched == null) continue;
                    double useUT;
                    string evidence;
                    if (!ReFlyInvokeHold.TryFirstFutureUse(rec, ledgerActions, rewindUT, out useUT, out evidence))
                        continue;
                    if (claim != null && !(useUT < claim.UT)) continue;
                    claim = new SealingClaim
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
                    };
                }
            }
            return claim != null;
        }

        private static Recording MatchSlotVessel(
            IReadOnlyList<Recording> slotVesselRecordings, uint pid, string claimGuid)
        {
            for (int i = 0; i < slotVesselRecordings.Count; i++)
            {
                Recording rec = slotVesselRecordings[i];
                if (rec == null || rec.IsDebris || rec.VesselPersistentId != pid) continue;
                if (VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(rec.RecordedVesselGuid, claimGuid))
                    continue;
                return rec;
            }
            return null;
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
                    Recording matched = MatchSlotVessel(slotVesselRecordings, pid, stop.Endpoint.LaunchGuid);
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
        /// committed), then in the committed store; the slot's own tree is that tree, so its
        /// own recordings (the vessel's later segments, its own EVA and Board, a Re-Fly fork)
        /// never seal it. A later mission's use is read first (deleting a route would not
        /// re-open that slot), then the committed and dormant routes. Logs the verdict once
        /// per change.
        /// </summary>
        internal static bool IsSlotSealed(
            RewindPoint rp, ChildSlot slot, Recording subject, RecordingTree treeContext,
            out SealingClaim claim)
        {
            claim = null;
            if (rp == null || slot == null)
                return false;

            var scenario = ParsekScenario.Instance;
            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes;

            var slotRecordings = new List<Recording>(3);
            AddSlotRecording(slotRecordings, subject);
            AddSlotRecording(slotRecordings, Lookup(slot.OriginChildRecordingId, treeContext));
            string tipId = slot.EffectiveRecordingId(supersedes);
            if (!string.IsNullOrEmpty(tipId))
                AddSlotRecording(slotRecordings, Lookup(tipId, treeContext));
            if (slotRecordings.Count == 0)
                return false;

            string slotTreeId = treeContext != null
                && (subject == null || string.Equals(subject.TreeId, treeContext.Id, StringComparison.Ordinal)
                    || (treeContext.Recordings != null && treeContext.Recordings.ContainsKey(subject.RecordingId ?? "")))
                ? treeContext.Id
                : slotRecordings[0].TreeId;

            bool sealedNow = TryFindSealingClaim(
                rp.UT, slotRecordings, slotTreeId,
                RecordingStore.CommittedTrees,
                EffectiveState.ComputeELS(),
                out claim)
                || TryFindDeliveringRoute(slotRecordings, Logistics.RouteStore.CommittedRoutes, out claim)
                || TryFindDeliveringRoute(slotRecordings, Logistics.RouteStore.DormantRoutes, out claim);

            var ic = CultureInfo.InvariantCulture;
            string slotKey = (rp.RewindPointId ?? "<no-id>") + "|" + slot.SlotIndex.ToString(ic);
            ParsekLog.VerboseOnChange(Tag,
                identity: "interaction-seal|" + slotKey,
                stateKey: sealedNow
                    ? "sealed|" + claim.Kind + "|" + (claim.TreeId ?? claim.RouteId) + "|"
                        + (claim.BranchPointId ?? claim.ClaimantRecordingId)
                    : "open",
                message: sealedNow && claim.IsRoute
                    ? string.Format(ic,
                        "Interaction seal: rp={0} slot={1} sealed by route={2} delivering to pid={3} slotRec={4}",
                        rp.RewindPointId ?? "<no-id>", slot.SlotIndex, claim.RouteId ?? "<no-id>",
                        claim.Pid, claim.SlotRecordingId)
                    : sealedNow
                    ? string.Format(ic,
                        "Interaction seal: rp={0} slot={1} sealed by tree={2} kind={3} bp={4} ut={5} " +
                        "claimant={6} pid={7} slotRec={8} (a later mission used this vessel)",
                        rp.RewindPointId ?? "<no-id>", slot.SlotIndex, claim.TreeId, claim.Kind,
                        claim.BranchPointId ?? "<none>", claim.UT.ToString("F1", ic),
                        claim.ClaimantRecordingId ?? "<none>", claim.Pid, claim.SlotRecordingId)
                    : string.Format(ic,
                        "Interaction seal: rp={0} slot={1} open (no later mission uses its vessel)",
                        rp.RewindPointId ?? "<no-id>", slot.SlotIndex));
            return sealedNow;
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
