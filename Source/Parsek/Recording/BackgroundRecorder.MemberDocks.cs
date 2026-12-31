using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A dock (or claw grab) nobody flies: ships of the live flight that couple while both are in
    // the background. Stock's Part.Couple fires onPartCouple before the merge, then removes the
    // absorbed ship with DestroyImmediate, which fires onVesselDestroy only: no Parsek handler
    // hears that the ship is gone (todo BACKGROUND-SHIP-ABSORBED-KEEPS-NO-ENDING).
    internal partial class BackgroundRecorder
    {
        /// <summary>Which sides of a couple nobody flies are background members of the tree.</summary>
        internal enum MemberDockKind
        {
            None,
            BothMembers,
            /// <summary>A member was absorbed by a ship outside the flight.</summary>
            AbsorbedMember,
            /// <summary>A member absorbed a ship outside the flight.</summary>
            SurvivorMember
        }

        /// <summary>One couple noted at onPartCouple, waiting for the merged ship.</summary>
        internal struct PendingMemberDock
        {
            public MemberDockKind Kind;
            public uint AbsorbedPid;
            public uint SurvivorPid;
            public string SurvivorName;
            /// <summary>The branch point's partner stamp (0 for a kerbal) and its launch guid.</summary>
            public uint PartnerPid;
            public string PartnerGuid;
            public double CoupleUT;
            /// <summary>The surviving ship's pose at the couple: the merged child starts on it.</summary>
            public TrajectoryPoint? SurvivorPoint;
        }

        private readonly List<PendingMemberDock> pendingMemberDocks = new List<PendingMemberDock>();

        /// <summary>
        /// Told of every dock written into the tree: the merged ship's recording, the ship (null when it
        /// is gone) and the launch guid of the partner the branch point names.
        /// </summary>
        internal Action<Recording, Vessel, string> MemberDockBranched;

        internal bool HasPendingMemberDocks => pendingMemberDocks.Count > 0;

        /// <summary>
        /// Pure: whether a couple is a dock this recorder must branch, and for which sides.
        /// <paramref name="recordedPid"/> is the ship the flight's recorder owns, running or
        /// stopped (0 for none): its docks belong to <c>OnPartCouple</c>'s own merge, and so does
        /// any couple while such a merge is pending. A pair with no member that records its own
        /// ship is left alone: debris never comes back as a ship, and the merged child would have
        /// no parent to be debris of. <paramref name="reason"/> names a refusal.
        /// </summary>
        internal static MemberDockKind DecideMemberDock(
            uint absorbedPid, uint survivorPid, uint recordedPid, bool dockMergePending,
            bool absorbedIsMember, bool absorbedIsDebris,
            bool survivorIsMember, bool survivorIsDebris,
            out string reason)
        {
            reason = null;
            if (absorbedPid == 0u || survivorPid == 0u)
                reason = "unknown-ship";
            else if (absorbedPid == survivorPid)
                reason = "one-ship";
            else if (!absorbedIsMember && !survivorIsMember)
                reason = "no-member";
            else if (recordedPid != 0u && (absorbedPid == recordedPid || survivorPid == recordedPid))
                reason = "recorded-ship";
            else if (dockMergePending)
                reason = "dock-merge-pending";
            else if ((!absorbedIsMember || absorbedIsDebris) && (!survivorIsMember || survivorIsDebris))
                reason = "debris-only";
            if (reason != null)
                return MemberDockKind.None;
            if (absorbedIsMember && survivorIsMember)
                return MemberDockKind.BothMembers;
            return absorbedIsMember ? MemberDockKind.AbsorbedMember : MemberDockKind.SurvivorMember;
        }

        /// <summary>
        /// onPartCouple, before stock merges the ships: notes a dock of background members for
        /// <see cref="CompletePendingMemberDocks"/>, with the boundary sample of each member's
        /// recording. True when noted.
        /// </summary>
        internal bool NoteMemberDock(Part from, Part to, uint recordedPid, bool dockMergePending)
        {
            Vessel absorbed = from != null ? from.vessel : null;
            Vessel survivor = to != null ? to.vessel : null;
            if (tree == null || absorbed == null || survivor == null)
                return false;
            uint absorbedPid = absorbed.persistentId;
            uint survivorPid = survivor.persistentId;

            // A piece an open separation window still holds joins the background first.
            if (!tree.BackgroundMap.ContainsKey(absorbedPid))
                EmitSeparationWindowHoldingChild(absorbedPid, "held-piece-docks");
            if (!tree.BackgroundMap.ContainsKey(survivorPid))
                EmitSeparationWindowHoldingChild(survivorPid, "held-piece-docks");

            Recording absorbedRec = ResolveOpenMemberRecording(absorbedPid);
            Recording survivorRec = ResolveOpenMemberRecording(survivorPid);
            string reason;
            MemberDockKind kind = DecideMemberDock(
                absorbedPid, survivorPid, recordedPid, dockMergePending,
                absorbedRec != null, absorbedRec != null && absorbedRec.IsDebris,
                survivorRec != null, survivorRec != null && survivorRec.IsDebris,
                out reason);
            if (kind == MemberDockKind.None)
            {
                ParsekLog.Verbose("BgRecorder",
                    $"Member dock not branched here: absorbedPid={absorbedPid} survivorPid={survivorPid} " +
                    $"recordedPid={recordedPid} reason={reason}");
                return false;
            }

            double coupleUT = Planetarium.GetUniversalTime();
            AppendStructuralEventSnapshot(coupleUT, new List<Vessel>(2) { absorbed, survivor }, "Dock");

            // The recorded side is the member; with two, the ship that survives, so the stamp
            // names the absorbed one, as at a dock of the flown ship onto a background member.
            uint selfPid = kind == MemberDockKind.AbsorbedMember ? absorbedPid : survivorPid;
            uint partnerPid = ParsekFlight.ResolveDockPartnerPidFromEvent(absorbedPid, survivorPid, selfPid);
            uint stampPid = ParsekFlight.ResolveBranchPartnerStampPid(
                partnerPid, selfPid, partnerPid == absorbedPid ? absorbed.isEVA : survivor.isEVA);
            pendingMemberDocks.Add(new PendingMemberDock
            {
                Kind = kind,
                AbsorbedPid = absorbedPid,
                SurvivorPid = survivorPid,
                SurvivorName = Recording.ResolveLocalizedName(survivor.vesselName),
                PartnerPid = stampPid,
                PartnerGuid = ParsekFlight.ResolveDockPartnerGuidFromEvent(
                    stampPid,
                    absorbedPid, AnchorDetector.TryReadLiveVesselGuid(absorbed),
                    survivorPid, AnchorDetector.TryReadLiveVesselGuid(survivor)),
                CoupleUT = coupleUT,
                SurvivorPoint = loadedStates.ContainsKey(survivorPid)
                    ? (TrajectoryPoint?)FlightRecorder.ApplyStructuralEventFlag(
                        CreateAbsoluteTrajectoryPointFromVessel(
                            survivor, coupleUT, preferRootPartSurfacePose: true))
                    : null,
            });
            ParsekLog.Info("BgRecorder",
                $"Member dock noted: kind={kind} absorbedPid={absorbedPid} rec={absorbedRec?.RecordingId ?? "(outside)"} " +
                $"survivorPid={survivorPid} rec={survivorRec?.RecordingId ?? "(outside)"} partnerStamp={stampPid} " +
                $"ut={coupleUT.ToString("F2", CultureInfo.InvariantCulture)}");
            return true;
        }

        private Recording ResolveOpenMemberRecording(uint pid)
        {
            string recordingId;
            Recording rec;
            if (!tree.BackgroundMap.TryGetValue(pid, out recordingId) || recordingId == null
                || !tree.Recordings.TryGetValue(recordingId, out rec) || rec == null
                || rec.VesselDestroyed)
                return null;
            return rec;
        }

        /// <summary>
        /// Branches every noted dock whose couple call has returned: the next Update, or earlier
        /// when the tree is about to be saved, finalized or switched (every caller of
        /// <see cref="FlushBackgroundSeparationWindows"/>), another couple comes in, or the
        /// merged ship is about to be destroyed. Stock merges inside the couple call, so nothing
        /// read here is still to come. Returns the number of docks branched.
        /// </summary>
        internal int CompletePendingMemberDocks(string reason)
        {
            if (pendingMemberDocks.Count == 0)
                return 0;
            // A joint break of the same frame names the recording that was open at the break:
            // it goes first, and the dock then ends whatever recording that left open.
            var docks = new List<PendingMemberDock>(pendingMemberDocks);
            pendingMemberDocks.Clear();
            RunPendingSplitChecks();

            int branched = 0;
            for (int i = 0; i < docks.Count; i++)
            {
                PendingMemberDock dock = docks[i];
                if (FlightRecorder.FindVesselByPid(dock.AbsorbedPid) != null)
                {
                    ParsekLog.Warn("BgRecorder",
                        $"Member dock not branched: the absorbed ship is still there " +
                        $"(absorbedPid={dock.AbsorbedPid} survivorPid={dock.SurvivorPid} reason={reason})");
                    continue;
                }
                if (BranchMemberDock(dock, FlightRecorder.FindVesselByPid(dock.SurvivorPid), reason) != null)
                    branched++;
            }
            return branched;
        }

        /// <summary>
        /// Writes one dock into the tree in the shape a dock of the flown ship gives
        /// (<c>ParsekFlightSplitBrancher.CreateMergeBranch</c>): each member's recording ends
        /// Docked at the couple, a Dock branch point has them as parents, and its one child
        /// records the merged ship, in the background. A ship outside the flight is no parent:
        /// the branch point's partner stamp is the flight's claim on it. No route window is
        /// taken: nobody flew this transfer. <paramref name="merged"/> null (the ship is gone)
        /// still branches, with a child that has no snapshot. Returns the child; null when no
        /// member recording is open any more.
        /// </summary>
        internal Recording BranchMemberDock(PendingMemberDock dock, Vessel merged, string reason)
        {
            var parents = new List<Recording>(2);
            var parentPids = new List<uint>(2);
            AddMemberDockParent(dock.SurvivorPid, parents, parentPids);
            AddMemberDockParent(dock.AbsorbedPid, parents, parentPids);
            if (parents.Count == 0)
            {
                ParsekLog.Warn("BgRecorder",
                    $"Member dock not branched: no open member recording (absorbedPid={dock.AbsorbedPid} " +
                    $"survivorPid={dock.SurvivorPid} reason={reason})");
                return null;
            }

            var parentIds = new List<string>(2);
            for (int i = 0; i < parents.Count; i++)
                parentIds.Add(parents[i].RecordingId);
            // A ship of this tree whose recording already ended in a prediction is flown on by
            // this dock (owner ruling Q1b), as at a dock of the flown ship.
            if (parents.Count == 1)
            {
                uint otherPid = parentPids[0] == dock.SurvivorPid ? dock.AbsorbedPid : dock.SurvivorPid;
                string leafId = ParsekFlight.TakeOverPredictedMergePartnerLeaf(
                    tree, otherPid, 0u, dock.PartnerPid, dock.PartnerGuid, merged, dock.CoupleUT, "MemberDock");
                Recording leaf;
                if (leafId != null && tree.Recordings.TryGetValue(leafId, out leaf) && leaf != null)
                {
                    parentIds.Add(leafId);
                    parents.Add(leaf);
                    parentPids.Add(0u);
                }
            }

            string mergedName = (merged != null ? Recording.ResolveLocalizedName(merged.vesselName) : null)
                ?? dock.SurvivorName ?? "Merged Vessel";
            var (bp, child) = ParsekFlight.BuildMergeBranchData(
                parentIds, tree.Id, dock.CoupleUT, BranchPointType.Dock,
                dock.SurvivorPid, mergedName,
                branchPartnerPid: dock.PartnerPid, branchPartnerGuid: dock.PartnerGuid);

            for (int i = 0; i < parents.Count; i++)
                EndMemberAtDock(parents[i], parentPids[i], bp.Id, dock.CoupleUT,
                    parentPids[i] == dock.SurvivorPid ? dock.SurvivorPoint : null);

            if (merged != null)
                CaptureChildStartState(child, merged);
            else
                ParsekLog.Warn("BgRecorder",
                    $"Member dock: merged ship pid={dock.SurvivorPid} not found, its recording has no snapshot");

            if (parents.Count == 1 && bp.TargetVesselPersistentId != 0u)
            {
                TakeoverCoastEvidence? coast = ParsekFlight.ReadTakeoverCoastEvidence(merged, dock.CoupleUT);
                if (coast.HasValue)
                {
                    if (tree.MergePartnerCoastEvidence == null)
                        tree.MergePartnerCoastEvidence = new Dictionary<string, TakeoverCoastEvidence>();
                    tree.MergePartnerCoastEvidence[bp.Id] = coast.Value;
                }
            }

            tree.BranchPoints.Add(bp);
            tree.AddOrReplaceRecording(child);
            tree.BackgroundMap[dock.SurvivorPid] = child.RecordingId;

            // An absorbed ship an earlier mission left behind never comes back at its end.
            uint suppressPid = ParsekFlight.ResolveDockMergeSpawnSuppressionPid(
                BranchPointType.Dock, bp.TargetVesselPersistentId, dock.SurvivorPid);
            int superseded = suppressPid != 0u
                ? TreeCommitService.MarkTerminalSpawnSupersededByDockMerge(
                    suppressPid, dock.PartnerGuid, dock.SurvivorPid, child.RecordingId, "MemberDock")
                : 0;

            OnVesselBackgrounded(dock.SurvivorPid, initialTrajectoryPoint: dock.SurvivorPoint);

            ParsekLog.Info("BgRecorder",
                $"Background tree merge created: type={bp.Type} kind={dock.Kind} bp={bp.Id} " +
                $"parents=[{string.Join(",", parentIds)}] child={child.RecordingId} pid={dock.SurvivorPid} " +
                $"name='{child.VesselName}' target={bp.TargetVesselPersistentId} supersededSpawns={superseded} " +
                $"ut={dock.CoupleUT.ToString("F2", CultureInfo.InvariantCulture)} reason={reason}");
            MemberDockBranched?.Invoke(child, merged, dock.PartnerGuid);
            return child;
        }

        private void AddMemberDockParent(uint pid, List<Recording> parents, List<uint> parentPids)
        {
            Recording rec = ResolveOpenMemberRecording(pid);
            if (rec == null)
                return;
            parents.Add(rec);
            parentPids.Add(pid);
        }

        // pid 0: a taken-over leaf, which this recorder does not track. The survivor's couple
        // pose keeps CloseParentRecording from sampling the merged ship onto the row it ends.
        private void EndMemberAtDock(
            Recording rec, uint pid, string branchPointId, double coupleUT, TrajectoryPoint? boundaryPoint)
        {
            if (pid != 0u)
            {
                EmitBackgroundSeparationWindowNow(pid, "dock-closes-parent");
                CloseParentRecording(rec, pid, branchPointId, coupleUT, boundaryPoint);
                pendingInitialEnvironmentOverrides.Remove(pid);
                pendingInitialTrajectoryPoints.Remove(pid);
                pendingDebrisSeedParentAnchorPoints.Remove(pid);
                DebrisRelativeRecorderPolicy.NormalizeParentAnchoredRelativeRecording(
                    rec, $"EndMemberAtDock pid={pid}");
            }
            rec.ChildBranchPointId = branchPointId;
            rec.ExplicitEndUT = coupleUT;
            rec.StampTerminalState(TerminalState.Docked, "MemberDock.parent");
            rec.MarkFilesDirty();
        }
    }
}
