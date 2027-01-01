using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Verdict of <see cref="ForeignInventoryTransfer.Evaluate"/>. <see cref="Adopt"/> and
    /// <see cref="AppendToMember"/> record; everything else is a skip that names the
    /// condition it failed.
    /// </summary>
    internal enum ForeignInventoryTransferVerdict
    {
        Adopt,
        AppendToMember,
        NoActiveTree,
        NotRecording,
        ParsekWrite,
        ActiveVesselNotEva,
        ActiveVesselNotRecorded,
        NoChangedVessel,
        ChangedVesselIsActive,
        ChangedVesselIsGhost,
        ChangedVesselIsTreeMember
    }

    /// <summary>How the vessel whose inventory changed relates to the active tree.</summary>
    internal enum ForeignInventoryMembership
    {
        /// <summary>No recording of the tree carries the vessel: it is foreign.</summary>
        None,
        /// <summary>The vessel joined the tree through an earlier transfer.</summary>
        TransferMember,
        /// <summary>Any other tree vessel; its own recording's end snapshot carries the change.</summary>
        OtherMember
    }

    /// <summary>
    /// Pure decisions behind the foreign-vessel inventory transfer (design:
    /// docs/parsek-flight-recorder-design.md section 4.12, todo
    /// EVA-INVENTORY-MOVE-TO-FOREIGN-VESSEL-UNCLAIMED). When the EVA kerbal the tree is
    /// recording moves a stored part into or out of a container on a vessel that is not a
    /// member of the tree, that vessel joins the tree as a background member under an
    /// <see cref="BranchPointType.InventoryTransfer"/> branch point whose parent is the
    /// kerbal's recording (the kerbal keeps recording, as for a placed ground part). The
    /// member carries the transfer as a <see cref="SegmentEventType.PartAdded"/> /
    /// <see cref="SegmentEventType.PartRemoved"/> event, a ghosting trigger, so the ghost
    /// chain walker claims the vessel through its background-event scan and the member's
    /// own recording is the chain tip: after a rewind the vessel is a ghost until the
    /// member ends and then spawns in its recorded post-transfer form (design 12.5 / 12.6).
    /// </summary>
    internal static class ForeignInventoryTransfer
    {
        internal const string DetailsPrefix = "inventory";
        internal const string ConstructionDetailsPrefix = "construction";

        /// <summary>
        /// Is this <c>onModuleInventorySlotChanged</c> a transfer the tree must record? Stock
        /// fires it from <c>ModuleInventoryPart.StoreCargoPartAtSlot</c>,
        /// <c>ClearPartAtSlot</c>, <c>UpdateStackAmountAtSlot</c> and
        /// <c>RemoveNPartsFromInventory</c> on the module whose slot changed (never from
        /// <c>OnLoad</c>, which fires only <c>onModuleInventoryChanged</c>), so a recorded
        /// transfer is: the tree is recording its active EVA kerbal in the foreground, the
        /// changed module sits on another real vessel (not a ghost), and the change is not one
        /// of Parsek's own supply-route writes. A vessel with no recording in the tree is
        /// adopted; an earlier cargo partner gets one more event; any other tree vessel is left
        /// to its own recording, whose end snapshot carries the change. Another kerbal on EVA
        /// is a vessel like any other here: adopted, his own kerbal vessel is the member and
        /// its snapshot carries him as crew, so the tree holds him from the transfer on and an
        /// earlier mission's open-ended hold on him ends there (KerbalsModule's claim
        /// hand-off).
        /// </summary>
        internal static ForeignInventoryTransferVerdict Evaluate(
            bool hasActiveTree,
            bool recorderIsRecording,
            bool parsekWriteInProgress,
            bool activeVesselIsEva,
            uint activeVesselPid,
            uint activeRecordingVesselPid,
            uint changedVesselPid,
            bool changedVesselIsGhost,
            ForeignInventoryMembership membership)
        {
            if (!hasActiveTree) return ForeignInventoryTransferVerdict.NoActiveTree;
            if (!recorderIsRecording) return ForeignInventoryTransferVerdict.NotRecording;
            if (parsekWriteInProgress) return ForeignInventoryTransferVerdict.ParsekWrite;
            if (!activeVesselIsEva) return ForeignInventoryTransferVerdict.ActiveVesselNotEva;
            if (activeVesselPid == 0 || activeVesselPid != activeRecordingVesselPid)
                return ForeignInventoryTransferVerdict.ActiveVesselNotRecorded;
            if (changedVesselPid == 0) return ForeignInventoryTransferVerdict.NoChangedVessel;
            if (changedVesselPid == activeVesselPid)
                return ForeignInventoryTransferVerdict.ChangedVesselIsActive;
            if (changedVesselIsGhost) return ForeignInventoryTransferVerdict.ChangedVesselIsGhost;
            switch (membership)
            {
                case ForeignInventoryMembership.TransferMember:
                    return ForeignInventoryTransferVerdict.AppendToMember;
                case ForeignInventoryMembership.OtherMember:
                    return ForeignInventoryTransferVerdict.ChangedVesselIsTreeMember;
                default:
                    return ForeignInventoryTransferVerdict.Adopt;
            }
        }

        /// <summary>
        /// The event type of one slot change: fewer parts in the slot than before is a
        /// removal, otherwise an addition. With no earlier reading of the slot (the first
        /// change seen on that container) an emptied slot is a removal and an occupied one
        /// an addition. Both types are ghosting triggers, so the direction never changes
        /// the claim; it is the timeline's record of what happened.
        /// </summary>
        internal static SegmentEventType ClassifySlotChange(int? quantityBefore, int quantityAfter)
        {
            if (quantityBefore.HasValue)
                return quantityAfter < quantityBefore.Value
                    ? SegmentEventType.PartRemoved
                    : SegmentEventType.PartAdded;
            return quantityAfter <= 0 ? SegmentEventType.PartRemoved : SegmentEventType.PartAdded;
        }

        /// <summary>
        /// Reads one slot from a saved <c>ModuleInventoryPart</c> MODULE node (the stock
        /// <c>STOREDPARTS / STOREDPART { slotIndex, partName, quantity }</c> layout, as
        /// <c>StoredPart.Save</c> writes it). True with the slot's part and quantity when the
        /// node holds it; true with quantity 0 when the node is readable but the slot is
        /// empty; false when there is no node.
        /// </summary>
        internal static bool TryReadStoredSlot(
            ConfigNode moduleNode, int slot, out string partName, out int quantity)
        {
            partName = null;
            quantity = 0;
            if (moduleNode == null) return false;
            ConfigNode stored = moduleNode.GetNode("STOREDPARTS");
            if (stored == null) return true;
            ConfigNode[] parts = stored.GetNodes("STOREDPART");
            for (int i = 0; i < parts.Length; i++)
            {
                int index;
                if (!int.TryParse(parts[i].GetValue("slotIndex"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out index) || index != slot)
                    continue;
                partName = parts[i].GetValue("partName");
                int q;
                quantity = int.TryParse(parts[i].GetValue("quantity"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out q) ? q : 1;
                return true;
            }
            return true;
        }

        internal static SegmentEvent BuildTransferSegmentEvent(
            double ut, SegmentEventType type, string partName, int slot, int quantityAfter,
            uint containerPartPid)
        {
            return new SegmentEvent
            {
                ut = ut,
                type = type,
                details = string.Format(CultureInfo.InvariantCulture,
                    "{0} part={1} slot={2} qty={3} container={4}",
                    DetailsPrefix,
                    string.IsNullOrEmpty(partName) ? "unknown" : partName,
                    slot,
                    quantityAfter,
                    containerPartPid)
            };
        }

        /// <summary>
        /// One EVA construction change on a foreign vessel (todo
        /// EVA-CONSTRUCTION-ON-FOREIGN-VESSEL-UNCLAIMED): a part the kerbal attached to it is a
        /// <see cref="SegmentEventType.PartAdded"/>, a part he detached from it a
        /// <see cref="SegmentEventType.PartRemoved"/>. Same claim and adoption as an inventory
        /// transfer; only the details differ.
        /// </summary>
        internal static SegmentEvent BuildConstructionSegmentEvent(
            double ut, bool attached, string partName, uint partPid)
        {
            return new SegmentEvent
            {
                ut = ut,
                type = attached ? SegmentEventType.PartAdded : SegmentEventType.PartRemoved,
                details = string.Format(CultureInfo.InvariantCulture,
                    "{0} part={1} action={2} pid={3}",
                    ConstructionDetailsPrefix,
                    string.IsNullOrEmpty(partName) ? "unknown" : partName,
                    attached ? "attach" : "detach",
                    partPid)
            };
        }

        /// <summary>
        /// The terminal reason of a foreign vessel stock removed because the recorded kerbal picked
        /// one of its parts up in EVA construction (archived todo
        /// CONSTRUCTION-PICKUP-OF-FOREIGN-LOOSE-PART-UNCLAIMED).
        /// </summary>
        internal const string ConstructionPickupTerminalReason = "ForeignConstructionPickup";

        /// <summary>The <c>reason=</c> token of that stamp's <c>Recording terminal:</c> line.</summary>
        internal const string ConstructionPickupLogReason = "foreign-part-picked-up";

        /// <summary>
        /// The pick-up of a foreign loose part in EVA construction: the part went into the
        /// kerbal's hand and stock killed its vessel (with any other parts it had). A
        /// <see cref="SegmentEventType.PartRemoved"/> like a detach; only the action differs.
        /// </summary>
        internal static SegmentEvent BuildConstructionPickupSegmentEvent(
            double ut, string partName, uint partPid)
        {
            return new SegmentEvent
            {
                ut = ut,
                type = SegmentEventType.PartRemoved,
                details = string.Format(CultureInfo.InvariantCulture,
                    "{0} part={1} action=pickup pid={2}",
                    ConstructionDetailsPrefix,
                    string.IsNullOrEmpty(partName) ? "unknown" : partName,
                    partPid)
            };
        }

        /// <summary>
        /// Should a vessel outside the tree that dies at the destroy seam be adopted as the
        /// picked-up part? Only a death the pocket classifier reads as the EVA-construction
        /// pick-up (<see cref="VesselDeathKind.Disassembled"/>), and only when the transfer gate
        /// adopts it (the tree records its EVA kerbal, the vessel is real, not a ghost, and no
        /// recording of the tree carries it). Any other death keeps today's handling.
        /// </summary>
        internal static bool ShouldAdoptConstructionPickup(
            VesselDeathKind deathKind, ForeignInventoryTransferVerdict verdict)
        {
            return deathKind == VesselDeathKind.Disassembled
                && verdict == ForeignInventoryTransferVerdict.Adopt;
        }

        /// <summary>
        /// Wires the picked-up foreign vessel into the tree as an InventoryTransfer member that
        /// ends where it starts: the pick-up event, the vessel's last pose as its one trajectory
        /// point (a member with none would be pruned as a zero-point leaf), and the
        /// <see cref="TerminalState.Disassembled"/> stamp at the pick-up UT. The member keeps its
        /// BackgroundMap entry so the same destroy event finishes it as it finishes a pocketed
        /// tree member (the deferred destruction check persists it and drops the entry). Its
        /// recorded launch (pid and guid) is what holds the real vessel back after a rewind to
        /// before the pick-up (<see cref="ReFlyInvokeHold.Classify(IReadOnlyList{ValueTuple{uint, string}}, ICollection{uint}, IReadOnlyList{Recording}, IReadOnlyList{GameAction}, double, out int)"/>,
        /// evidence <c>flies</c>): a Disassembled member never spawns, so the vessel does not
        /// come back. The retrieval of a foreign ground part joins the same way, stamped
        /// <see cref="GroundPartPlacement.RetrievedTerminalReason"/>.
        /// </summary>
        internal static void AttachPickedUpMember(
            RecordingTree tree, Recording parentRec, BranchPoint bp, Recording member,
            SegmentEvent pickup, TrajectoryPoint? lastPose, double ut,
            string terminalReason = ConstructionPickupTerminalReason)
        {
            AttachMember(tree, parentRec, bp, member, pickup);
            if (lastPose.HasValue)
            {
                if (member.Points == null) member.Points = new List<TrajectoryPoint>();
                member.Points.Add(lastPose.Value);
            }
            ParsekFlight.ApplyDisassembledTerminal(member, ut, terminalReason);
        }

        internal static string FormatConstructionPickupSkipLog(
            ForeignInventoryTransferVerdict verdict, uint changedVesselPid, uint activeVesselPid,
            string partName, uint partPid)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Foreign construction pick-up not recorded: reason={0} changedVesselPid={1} " +
                "activePid={2} part='{3}' partPid={4}",
                verdict,
                changedVesselPid,
                activeVesselPid,
                string.IsNullOrEmpty(partName) ? "(none)" : partName,
                partPid);
        }

        internal static string FormatConstructionSkipLog(
            ForeignInventoryTransferVerdict verdict, bool attached, uint changedVesselPid,
            uint activeVesselPid, string partName, uint partPid)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Foreign construction change not recorded: reason={0} action={1} changedVesselPid={2} " +
                "activePid={3} part='{4}' partPid={5}",
                verdict,
                attached ? "attach" : "detach",
                changedVesselPid,
                activeVesselPid,
                string.IsNullOrEmpty(partName) ? "(none)" : partName,
                partPid);
        }

        /// <summary>
        /// How <paramref name="vesselPid"/> relates to <paramref name="tree"/>: an earlier
        /// cargo partner (its BackgroundMap recording is an InventoryTransfer child), another
        /// tree vessel (any other BackgroundMap entry, the active recording, or any recording
        /// of the tree that carried the pid), or foreign.
        /// </summary>
        internal static ForeignInventoryMembership ResolveMembership(
            RecordingTree tree, uint vesselPid)
        {
            if (tree == null || vesselPid == 0) return ForeignInventoryMembership.None;
            string recId;
            Recording rec;
            if (tree.BackgroundMap != null
                && tree.BackgroundMap.TryGetValue(vesselPid, out recId)
                && tree.Recordings.TryGetValue(recId, out rec) && rec != null)
            {
                return IsTransferMember(tree, rec)
                    ? ForeignInventoryMembership.TransferMember
                    : ForeignInventoryMembership.OtherMember;
            }
            foreach (Recording r in tree.Recordings.Values)
            {
                if (r != null && r.VesselPersistentId == vesselPid)
                    return ForeignInventoryMembership.OtherMember;
            }
            return ForeignInventoryMembership.None;
        }

        /// <summary>
        /// The recording that carries <paramref name="vesselPid"/> in the background as a ship of
        /// the flight itself, not as a cargo partner; null for any other vessel.
        /// </summary>
        internal static Recording ResolveOwnShipRecording(RecordingTree tree, uint vesselPid)
        {
            string recId;
            Recording rec;
            if (tree == null || vesselPid == 0 || tree.BackgroundMap == null
                || !tree.BackgroundMap.TryGetValue(vesselPid, out recId)
                || !tree.Recordings.TryGetValue(recId, out rec) || rec == null)
                return null;
            return IsTransferMember(tree, rec) ? null : rec;
        }

        /// <summary>
        /// True when <paramref name="rec"/> was created by an
        /// <see cref="BranchPointType.InventoryTransfer"/> branch point of <paramref name="tree"/>.
        /// </summary>
        internal static bool IsTransferMember(RecordingTree tree, Recording rec)
        {
            if (tree?.BranchPoints == null || rec == null
                || string.IsNullOrEmpty(rec.ParentBranchPointId))
                return false;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp == null || bp.Id != rec.ParentBranchPointId) continue;
                return bp.Type == BranchPointType.InventoryTransfer;
            }
            return false;
        }

        /// <summary>
        /// True when <paramref name="rec"/> is the merged child of a Dock or Board onto a vessel
        /// from outside its tree: a kerbal boarding a foreign vessel's hatch or taking its seat,
        /// or a docking that the foreign vessel survives. The branch point names the partner
        /// (<c>TargetVesselPersistentId</c>), the child flies that same vessel, and no recording
        /// of the tree flew it before the merge (an in-tree partner is a background parent of
        /// the branch point, or an earlier recording of the tree). Like an InventoryTransfer
        /// member, such a child flies a vessel that existed before its tree, so the in-flight
        /// commit's adoption stamp names a vessel the tree never created.
        /// </summary>
        internal static bool IsForeignMergeAdoptionChild(RecordingTree tree, Recording rec)
        {
            if (tree?.BranchPoints == null || rec == null || rec.VesselPersistentId == 0
                || string.IsNullOrEmpty(rec.ParentBranchPointId))
                return false;
            BranchPoint bp = null;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint candidate = tree.BranchPoints[i];
                if (candidate != null && candidate.Id == rec.ParentBranchPointId)
                {
                    bp = candidate;
                    break;
                }
            }
            if (bp == null
                || (bp.Type != BranchPointType.Dock && bp.Type != BranchPointType.Board)
                || bp.TargetVesselPersistentId == 0
                || bp.TargetVesselPersistentId != rec.VesselPersistentId)
                return false;
            if (tree.Recordings == null)
                return true;
            foreach (Recording other in tree.Recordings.Values)
            {
                if (other == null || ReferenceEquals(other, rec)
                    || other.VesselPersistentId != bp.TargetVesselPersistentId)
                    continue;
                bool isParent = !string.IsNullOrEmpty(other.RecordingId)
                    && bp.ParentRecordingIds != null
                    && bp.ParentRecordingIds.Contains(other.RecordingId);
                if (isParent || other.StartUT < bp.UT - MergeAdoptionStartToleranceSeconds)
                    return false;
            }
            return true;
        }

        // A segment of the merged child's own chain starts at the merge UT; anything that
        // starts earlier flew the partner inside the tree before the merge.
        private const double MergeAdoptionStartToleranceSeconds = 0.5;

        /// <summary>
        /// True when <paramref name="rec"/> is a standalone switch segment (a
        /// <c>SwitchSegmentSessionId</c> and no parent branch point) of a vessel no earlier
        /// recording of <paramref name="tree"/> flew: the player switched to a vessel from
        /// outside the tree, such as a stranded contract pod he flies to its rescue. Like an
        /// InventoryTransfer member, the segment flies a vessel that existed before its tree,
        /// so the in-flight commit's adoption stamp on its tip names a vessel the tree never
        /// created, and the tree's replay ghosts that vessel instead of producing a second one.
        /// </summary>
        internal static bool IsForeignSwitchSegment(RecordingTree tree, Recording rec)
        {
            if (tree == null || rec == null || rec.VesselPersistentId == 0
                || string.IsNullOrEmpty(rec.SwitchSegmentSessionId)
                || !string.IsNullOrEmpty(rec.ParentBranchPointId))
                return false;
            if (tree.Recordings == null)
                return true;
            foreach (Recording other in tree.Recordings.Values)
            {
                if (other == null || ReferenceEquals(other, rec)
                    || other.VesselPersistentId != rec.VesselPersistentId)
                    continue;
                if (other.StartUT < rec.StartUT - MergeAdoptionStartToleranceSeconds)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Ids of every recording in <paramref name="trees"/> that flies a vessel its tree
        /// adopted from outside: the InventoryTransfer members, the merged children of a Dock
        /// or Board onto a foreign vessel (<see cref="IsForeignMergeAdoptionChild"/>) and the
        /// standalone switch segments of a foreign vessel (<see cref="IsForeignSwitchSegment"/>). The
        /// rewind's strip scope and its OnLoad launch-identity strip treat every one of them
        /// alike: the rewind save holds the adopted vessel's pre-adoption self, which the chain
        /// walker claims and holds, instead of a vessel the tree's replay produces again.
        /// </summary>
        internal static HashSet<string> CollectForeignAdoptedVesselMemberRecordingIds(
            IEnumerable<RecordingTree> trees)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (trees == null) return ids;
            int transferMembers = 0;
            int mergeChildren = 0;
            int switchSegments = 0;
            foreach (RecordingTree tree in trees)
            {
                if (tree?.Recordings == null) continue;
                foreach (Recording rec in tree.Recordings.Values)
                {
                    if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) continue;
                    if (IsTransferMember(tree, rec))
                    {
                        if (ids.Add(rec.RecordingId)) transferMembers++;
                    }
                    else if (IsForeignMergeAdoptionChild(tree, rec))
                    {
                        if (ids.Add(rec.RecordingId)) mergeChildren++;
                    }
                    else if (IsForeignSwitchSegment(tree, rec))
                    {
                        if (ids.Add(rec.RecordingId)) switchSegments++;
                    }
                }
            }
            if (mergeChildren > 0 || switchSegments > 0)
                ParsekLog.Verbose("Rewind",
                    $"Foreign adoption members: transferMembers={transferMembers} " +
                    $"foreignMergeChildren={mergeChildren} foreignSwitchSegments={switchSegments}");
            return ids;
        }

        /// <summary>
        /// The InventoryTransfer member of <paramref name="holder"/>'s own tree whose vessel is
        /// the one <paramref name="holder"/> spawned or adopted (its
        /// <c>SpawnedVesselPersistentId</c>), or null. Such a spawn names a foreign vessel the
        /// tree adopted, never a vessel the tree created: the member itself (adoption stamp at
        /// commit) or its chain tip (a preserve-identity spawn) both carry the foreign pid.
        /// </summary>
        internal static Recording FindAdoptedForeignVesselMember(
            Recording holder,
            IReadOnlyList<Recording> recordings,
            ICollection<string> transferMemberIds)
        {
            if (holder == null || holder.SpawnedVesselPersistentId == 0
                || recordings == null || transferMemberIds == null || transferMemberIds.Count == 0)
                return null;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording member = recordings[i];
                if (member == null || string.IsNullOrEmpty(member.RecordingId)
                    || !transferMemberIds.Contains(member.RecordingId))
                    continue;
                if (member.VesselPersistentId == holder.SpawnedVesselPersistentId
                    && string.Equals(member.TreeId, holder.TreeId, StringComparison.Ordinal))
                    return member;
            }
            return null;
        }

        /// <summary>
        /// The kerbal pick-up that took <paramref name="holder"/>'s spawned vessel: an
        /// InventoryTransfer member stamped <see cref="TerminalState.Disassembled"/> (a foreign
        /// construction pick-up or a foreign ground part retrieval, both adopted at the vessel's
        /// destroy) whose recorded vessel is the holder's spawn claim
        /// (<see cref="VesselLaunchIdentity.LiveVesselIsRecordedSpawn"/> against the member's
        /// pid and launch guid: a unique spawn pid matches alone, an adoption stamp also needs
        /// the guids not to conclusively differ). Searched in the given trees in order; the
        /// first match wins and <paramref name="memberTreeIndex"/> names its tree. Null when
        /// none. Pure.
        /// </summary>
        internal static Recording FindPickUpMemberOfSpawnClaim(
            Recording holder, IReadOnlyList<RecordingTree> trees, out int memberTreeIndex)
        {
            memberTreeIndex = -1;
            if (holder == null || holder.SpawnedVesselPersistentId == 0 || trees == null)
                return null;
            // Fast path: once the pick-up's flight committed, its commit marked this spawn
            // superseded by that member (spawned-pid-match), so a keyed lookup per tree finds
            // it without walking every recording on every flight frame.
            string supersededBy = holder.TerminalSpawnSupersededByRecordingId;
            if (!string.IsNullOrEmpty(supersededBy))
            {
                for (int t = 0; t < trees.Count; t++)
                {
                    RecordingTree tree = trees[t];
                    if (tree?.Recordings == null) continue;
                    if (tree.Recordings.TryGetValue(supersededBy, out Recording marked)
                        && IsPickUpMemberOfSpawnClaim(holder, tree, marked))
                    {
                        memberTreeIndex = t;
                        return marked;
                    }
                }
            }
            for (int t = 0; t < trees.Count; t++)
            {
                RecordingTree tree = trees[t];
                if (tree?.Recordings == null) continue;
                foreach (Recording member in tree.Recordings.Values)
                {
                    if (!IsPickUpMemberOfSpawnClaim(holder, tree, member))
                        continue;
                    memberTreeIndex = t;
                    return member;
                }
            }
            return null;
        }

        /// <summary>
        /// The per-member test of <see cref="FindPickUpMemberOfSpawnClaim"/>: a recording of
        /// <paramref name="tree"/> other than <paramref name="holder"/> that is one of its
        /// InventoryTransfer members, stamped Disassembled, flying the holder's spawn claim.
        /// </summary>
        internal static bool IsPickUpMemberOfSpawnClaim(
            Recording holder, RecordingTree tree, Recording member)
        {
            if (member == null || ReferenceEquals(member, holder)
                || member.VesselPersistentId != holder.SpawnedVesselPersistentId
                || member.TerminalStateValue != TerminalState.Disassembled)
                return false;
            if (!string.IsNullOrEmpty(holder.RecordingId)
                && string.Equals(member.RecordingId, holder.RecordingId, StringComparison.Ordinal))
                return false;
            if (!IsTransferMember(tree, member))
                return false;
            return VesselLaunchIdentity.LiveVesselIsRecordedSpawn(
                holder, member.VesselPersistentId, member.RecordedVesselGuid);
        }

        /// <summary>
        /// <paramref name="recordings"/> without the InventoryTransfer members and the holders
        /// whose spawn is a vessel their tree adopted (<see cref="FindAdoptedForeignVesselMember"/>):
        /// the candidate set for the rewind's launch-identity strip, where a match on one of
        /// those would delete a vessel that existed before its tree.
        /// </summary>
        internal static List<Recording> ExcludeForeignAdoptions(
            IReadOnlyList<Recording> recordings,
            ICollection<string> transferMemberIds,
            out int excluded)
        {
            excluded = 0;
            var kept = new List<Recording>();
            if (recordings == null) return kept;
            bool any = transferMemberIds != null && transferMemberIds.Count > 0;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (any && rec != null
                    && ((!string.IsNullOrEmpty(rec.RecordingId)
                            && transferMemberIds.Contains(rec.RecordingId))
                        || FindAdoptedForeignVesselMember(rec, recordings, transferMemberIds) != null))
                {
                    excluded++;
                    continue;
                }
                kept.Add(rec);
            }
            return kept;
        }

        /// <summary>
        /// Builds the branch point and the member recording. The member is an ordinary
        /// background-recorded vessel: NOT debris (no TTL), NO parent-anchor contract (the
        /// kerbal walks; the vessel it changed does not follow him), generation = parent + 1.
        /// The branch point names no target vessel: the claim comes from the member's own
        /// transfer event (the chain walker's background-event scan).
        /// </summary>
        internal static (BranchPoint bp, Recording member) BuildMemberBranchData(
            string parentRecordingId,
            string treeId,
            double transferUT,
            uint foreignVesselPid,
            string foreignVesselName,
            int parentGeneration)
        {
            string memberId = Guid.NewGuid().ToString("N");
            string bpId = Guid.NewGuid().ToString("N");

            var bp = new BranchPoint
            {
                Id = bpId,
                UT = transferUT,
                Type = BranchPointType.InventoryTransfer,
                ParentRecordingIds = new List<string> { parentRecordingId },
                ChildRecordingIds = new List<string> { memberId }
            };

            var member = new Recording
            {
                RecordingId = memberId,
                TreeId = treeId,
                VesselPersistentId = foreignVesselPid,
                VesselName = foreignVesselName,
                RecordedVesselName = foreignVesselName,
                ParentBranchPointId = bpId,
                ExplicitStartUT = transferUT,
                IsDebris = false,
                Generation = parentGeneration + 1
            };

            return (bp, member);
        }

        /// <summary>
        /// Wires a freshly built member into the tree: the transfer event on the member, the
        /// branch point, the recording and its BackgroundMap entry. The caller then hands the
        /// vessel to the background recorder. The kerbal's ChildBranchPointId is NOT touched:
        /// he keeps recording.
        /// </summary>
        internal static void AttachMember(
            RecordingTree tree, Recording parentRec, BranchPoint bp, Recording member,
            SegmentEvent transfer)
        {
            AppendTransferEvent(member, transfer);
            tree.BranchPoints.Add(bp);
            tree.AddOrReplaceRecording(member);
            tree.BackgroundMap[member.VesselPersistentId] = member.RecordingId;

            ParsekLog.Info("Flight", string.Format(CultureInfo.InvariantCulture,
                "Foreign inventory transfer: vessel joined the tree vesselPid={0} name='{1}' rec={2} " +
                "parentRec={3} bp={4} ut={5:F2} event={6} details='{7}' snapshot={8}",
                member.VesselPersistentId,
                member.VesselName ?? "(null)",
                member.RecordingId,
                parentRec?.RecordingId ?? "(null)",
                bp.Id,
                bp.UT,
                transfer.type,
                transfer.details ?? "(none)",
                member.VesselSnapshot != null));
        }

        /// <summary>
        /// Appends one transfer event to a cargo partner's recording in stable UT order and
        /// marks its sidecar dirty (the background recorder never rewrites a member's
        /// SegmentEvents, so this list is the member's only copy).
        /// </summary>
        internal static void AppendTransferEvent(Recording member, SegmentEvent transfer)
        {
            if (member == null) return;
            if (member.SegmentEvents == null) member.SegmentEvents = new List<SegmentEvent>();
            member.SegmentEvents.Add(transfer);
            var sorted = FlightRecorder.StableSortByUT(member.SegmentEvents, e => e.ut);
            member.SegmentEvents.Clear();
            member.SegmentEvents.AddRange(sorted);
            member.MarkFilesDirty();
        }

        internal static string FormatSkipLog(
            ForeignInventoryTransferVerdict verdict, uint changedVesselPid, uint activeVesselPid,
            string partName, int slot)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Foreign inventory transfer not recorded: reason={0} changedVesselPid={1} activePid={2} " +
                "part='{3}' slot={4}",
                verdict,
                changedVesselPid,
                activeVesselPid,
                string.IsNullOrEmpty(partName) ? "(none)" : partName,
                slot);
        }
    }

    /// <summary>
    /// Marks Parsek's own writes into a live inventory (the supply-route pickup and
    /// delivery writers), so the foreign-transfer handler does not read them as a kerbal's
    /// transfer. Main-thread only; nests.
    /// </summary>
    internal static class ParsekInventoryWrites
    {
        private static int depth;

        internal static bool InProgress => depth > 0;

        internal static IDisposable Begin()
        {
            depth++;
            return new Scope();
        }

        private sealed class Scope : IDisposable
        {
            private bool disposed;

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                if (depth > 0) depth--;
            }
        }

        internal static void ResetForTesting()
        {
            depth = 0;
        }
    }
}
