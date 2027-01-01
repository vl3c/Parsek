using System;
using System.Collections.Generic;
using System.Globalization;
using KSP.UI.Screens;
using UnityEngine;

namespace Parsek
{
    // Background vessel split detection: split handling, parent close and trim, child registration, debris TTL and surface clearance.
    internal partial class BackgroundRecorder
    {
        #region Background Vessel Split Detection

        /// <summary>
        /// Called from Update() to process any pending background split checks, then to
        /// tick the per-parent separation windows (owner ruling Q15: a background
        /// separation is coalesced like a focused one).
        /// Must be called one frame after the joint break event to allow KSP to
        /// finalize the vessel split.
        /// </summary>
        internal void ProcessPendingSplitChecks()
        {
            RunPendingSplitChecks();
            CompletePendingMemberDocks("update");
            if (separationWindows.Count > 0)
                TickBackgroundSeparationWindows(Planetarium.GetUniversalTime());
        }

        /// <summary>One kerbal who came off a background ship in this frame.</summary>
        private struct KerbalWhoLeft
        {
            internal uint ShipPid;
            internal string ShipRecordingId;
            internal double UT;
            internal TrajectoryPoint? ShipPoint;
            // The flown side writes his EVA branch (ParsekFlightSplitBrancher).
            internal bool OwnBranch;
        }

        /// <summary>
        /// A kerbal who left <paramref name="parentPid"/> in this frame gets his EVA branch from the
        /// flown side: no split check of this frame takes him.
        /// </summary>
        internal void LeaveOutOfPendingSplitCheck(uint parentPid, uint childPid, uint childPartPid)
        {
            NoteKerbalWhoLeft(parentPid, childPid, childPartPid, ownBranch: true);
            ParsekLog.Verbose("BgRecorder",
                $"Pending split check of parentPid={parentPid} leaves out childPid={childPid}: it has its own branch");
        }

        /// <summary>
        /// Takes a kerbal out of the ship's split check. The check his own joint break scheduled goes:
        /// it names his part as the port that parted, and a piece that leaves after him in this
        /// frame must schedule its own. The order of the two <c>onVesselsUndocking</c>
        /// handlers does not matter.
        /// </summary>
        internal void NoteKerbalWhoLeft(uint shipPid, uint kerbalPid, uint kerbalPartPid, bool ownBranch)
        {
            if (!kerbalsWhoLeft.TryGetValue(kerbalPid, out KerbalWhoLeft left))
            {
                left.ShipPid = shipPid;
                left.UT = Planetarium.GetUniversalTime();
                tree.BackgroundMap.TryGetValue(shipPid, out left.ShipRecordingId);
            }
            left.OwnBranch |= ownBranch;
            if (kerbalPartPid != 0u && pendingBackgroundSplitChecks.TryGetValue(shipPid, out var check)
                && check.undockedPortPid == kerbalPartPid)
            {
                left.UT = check.branchUT;
                left.ShipPoint = check.parentBoundaryPoint;
                pendingBackgroundSplitChecks.Remove(shipPid);
                preBreakVesselPidSnapshots.Remove(shipPid);
            }
            kerbalsWhoLeft[kerbalPid] = left;
        }

        internal bool HasPendingSplitCheck(uint parentPid) => pendingBackgroundSplitChecks.ContainsKey(parentPid);

        /// <summary>Something left a background ship and the next Update writes it: until then the ship
        /// must stay a background leg.</summary>
        internal bool HasPendingDepartures => pendingBackgroundSplitChecks.Count > 0 || kerbalsWhoLeft.Count > 0;

        /// <summary>
        /// Runs the waiting checks before Update does: the flown side writes a branch off this ship in
        /// the frame of the break, and a check that ran after it would split the ended leg again.
        /// </summary>
        internal void RunPendingSplitCheckBeforeBranchOff(uint shipPid)
        {
            if (HasPendingSplitCheck(shipPid))
                RunPendingSplitChecks();
        }

        private void RunPendingSplitChecks()
        {
            if (pendingBackgroundSplitChecks.Count > 0)
            {
                // Copy keys to avoid modifying dict during iteration
                var pending = new List<KeyValuePair<uint, (double branchUT, string recordingId, TrajectoryPoint? parentBoundaryPoint, string splitCause, uint undockedPortPid)>>(
                    pendingBackgroundSplitChecks);
                pendingBackgroundSplitChecks.Clear();

                for (int i = 0; i < pending.Count; i++)
                {
                    uint parentPid = pending[i].Key;
                    double branchUT = pending[i].Value.branchUT;
                    string parentRecordingId = pending[i].Value.recordingId;
                    TrajectoryPoint? parentBoundaryPoint = pending[i].Value.parentBoundaryPoint;

                    HashSet<uint> preBreakPids;
                    preBreakVesselPidSnapshots.TryGetValue(parentPid, out preBreakPids);
                    preBreakVesselPidSnapshots.Remove(parentPid);

                    HandleBackgroundVesselSplit(
                        parentPid, branchUT, parentRecordingId, preBreakPids, parentBoundaryPoint,
                        pending[i].Value.splitCause, pending[i].Value.undockedPortPid);
                }
            }
            if (kerbalsWhoLeft.Count > 0)
                BranchKerbalsWhoLeft();
            undockOriginByNewPid.Clear();
        }

        /// <summary>
        /// The EVA branches of the kerbals who came off a ship nobody flies, after the ship's split
        /// check: its leg can be a new one by then, and the kerbals branch off that one.
        /// </summary>
        private void BranchKerbalsWhoLeft()
        {
            var byShip = new Dictionary<uint, List<uint>>();
            foreach (KeyValuePair<uint, KerbalWhoLeft> entry in kerbalsWhoLeft)
            {
                if (entry.Value.OwnBranch || tree.BackgroundMap.ContainsKey(entry.Key)) continue;
                if (!byShip.TryGetValue(entry.Value.ShipPid, out List<uint> kerbals))
                    byShip[entry.Value.ShipPid] = kerbals = new List<uint>();
                kerbals.Add(entry.Key);
            }
            foreach (KeyValuePair<uint, List<uint>> ship in byShip)
            {
                KerbalWhoLeft first = kerbalsWhoLeft[ship.Value[0]];
                if (!tree.BackgroundMap.TryGetValue(ship.Key, out string shipRecordingId))
                {
                    ParsekLog.Warn("BgRecorder",
                        $"Kerbals who left shipPid={ship.Key} are not recorded: the ship is no background vessel any more " +
                        $"(kerbals={ship.Value.Count} rec={first.ShipRecordingId ?? "(none)"})");
                    continue;
                }
                bool sameLeg = shipRecordingId == first.ShipRecordingId;
                HandleBackgroundVesselSplit(
                    ship.Key, sameLeg ? first.UT : Planetarium.GetUniversalTime(), shipRecordingId,
                    preBreakPids: null, parentBoundaryPoint: sameLeg ? first.ShipPoint : null,
                    splitCause: null, undockedPortPid: 0u, kerbalPids: ship.Value);
            }
            kerbalsWhoLeft.Clear();
        }

        /// <summary>
        /// Called when a background vessel may have split. Checks if new vessels appeared
        /// from the split. A decouple or a broken-off part feeds them into the parent's
        /// separation window (the focused shape: the parent recording continues, see
        /// <see cref="FeedBackgroundSeparationWindow"/>); an undock closes the parent and
        /// creates BranchPoint + parent continuation + child recordings here.
        /// Spent stages and debris get a TTL (stop recording after DebrisTTLSeconds or on destruction
        /// or when leaving physics bubble).
        /// </summary>
        internal void HandleBackgroundVesselSplit(uint parentPid, double branchUT,
            string parentRecordingId, HashSet<uint> preBreakPids,
            TrajectoryPoint? parentBoundaryPoint = null,
            string splitCause = "DECOUPLE",
            uint undockedPortPid = 0u,
            List<uint> kerbalPids = null)
        {
            if (tree == null) return;

            Recording parentRec;
            if (!tree.Recordings.TryGetValue(parentRecordingId, out parentRec))
            {
                ParsekLog.Warn("BgRecorder",
                    $"HandleBackgroundVesselSplit: parent recording not found: " +
                    $"parentPid={parentPid} recId={parentRecordingId}");
                return;
            }

            // Destroyed-parent guard: defense-in-depth for the (joint-break → next-frame
            // identity-loss-on-go-on-rails) race. The retirement seam at
            // OnBackgroundVesselGoOnRails drains pendingBackgroundSplitChecks /
            // preBreakVesselPidSnapshots, so ProcessPendingSplitChecks should not
            // normally dispatch here for a sealed parent. This guard pins the
            // invariant: a Destroyed parent does not spawn branch-point children.
            if (parentRec.VesselDestroyed)
            {
                ParsekLog.VerboseRateLimited("BgRecorder",
                    $"destroyed-skip.split.{parentPid}",
                    $"HandleBackgroundVesselSplit: skipping destroyed parent " +
                    $"parentPid={parentPid} rec={parentRecordingId}",
                    60.0);
                return;
            }

            List<string> kerbalNames = null;
            var newVesselInfos = kerbalPids != null
                ? ReadKerbalsWhoLeft(kerbalPids, out kerbalNames)
                : CollectNewBackgroundSplitVessels(parentPid, preBreakPids);

            if (newVesselInfos.Count == 0)
            {
                ParsekLog.Verbose("BgRecorder",
                    $"HandleBackgroundVesselSplit: no new vessels from parentPid={parentPid} — " +
                    $"joint break did not cause vessel split");
                return;
            }

            // Cascade depth cap (#284): if a plain-debris parent recording is already at
            // the generation cap, do not create any branch, child recordings, or parent
            // continuation. The parent stays in BackgroundMap/loadedStates and keeps
            // accumulating samples into its existing recording until destruction.
            // The new fragment vessels remain alive in KSP but become Parsek-orphans.
            // A controllable parent (crew or a probe core) records every breakup.
            // Logged at Info because it represents a real recording-policy decision
            // visible in the user-facing recording count, and only fires for
            // secondary/tertiary breakups (not per frame).
            Vessel liveParentForCap = FlightRecorder.FindVesselByPid(parentPid);
            bool liveParentOwnBranch = liveParentForCap != null
                && ParsekFlight.ShouldRecordAsOwnBranch(liveParentForCap);
            bool parentControllable = IsCascadeCapControllableParent(
                parentRec.IsDebris, liveParentOwnBranch);
            if (ShouldSkipForCascadeCap(parentRec.Generation, parentControllable))
            {
                ParsekLog.Info("BgRecorder",
                    $"Cascade depth cap fired: skipping background split — " +
                    $"parentRec={parentRec.DebugName} gen={parentRec.Generation} " +
                    $"parentPid={parentPid} parentIsDebris={parentRec.IsDebris} " +
                    $"liveParentOwnBranch={liveParentOwnBranch} skippedChildren={newVesselInfos.Count} " +
                    $"branchUT={branchUT:F1}");
                return;
            }
            if (parentRec.Generation >= MaxRecordingGeneration)
            {
                ParsekLog.Info("BgRecorder",
                    $"Cascade depth cap lifted for a controllable parent: " +
                    $"parentRec={parentRec.DebugName} gen={parentRec.Generation} " +
                    $"parentPid={parentPid} parentIsDebris={parentRec.IsDebris} " +
                    $"liveParentOwnBranch={liveParentOwnBranch} children={newVesselInfos.Count} " +
                    $"branchUT={branchUT:F1}");
            }

            // A split occurred. Build the branch structure.
            ParsekLog.Info("BgRecorder",
                $"Background vessel split detected: parentPid={parentPid} " +
                $"childCount={newVesselInfos.Count} branchUT={branchUT:F1} cause={(kerbalPids != null ? "EVA" : splitCause ?? "BROKE_OFF")}");

            // Owner ruling Q15 (2026-11-18): a decouple or a broken-off part gives the
            // focused shape - the parent recording continues and the pieces are grouped by
            // a coalescing window into one branch point. An undock closes the parent into
            // two children, which is the focused undock shape already.
            if (kerbalPids == null && IsCoalescedBackgroundSeparationCause(splitCause))
            {
                FeedBackgroundSeparationWindow(
                    parentPid, parentRecordingId, branchUT, splitCause, newVesselInfos);
                return;
            }

            // The undock closes the parent recording below: a separation window the parent
            // still holds is emitted first, onto the recording it belongs to.
            EmitBackgroundSeparationWindowNow(parentPid, "undock-closes-parent");

            BranchPointType branchType = kerbalPids != null
                ? BranchPointType.EVA : BackgroundUndockBranchType(undockedPortPid);

            // Build a BranchPoint and child recordings using our pure static method.
            // Children inherit parentRec.Generation + 1.
            var result = BuildBackgroundSplitBranchData(
                parentRecordingId, tree.Id, branchUT, branchType,
                parentPid, newVesselInfos, parentRec.Generation, splitCause);

            var bp = result.bp;
            bp.DecouplerPartId = undockedPortPid;
            var childRecordings = result.childRecordings;

            // Bug #298: snapshot parent engine/RCS state before CloseParentRecording
            // destroys loadedStates[parentPid].
            BackgroundVesselState parentLoaded;
            loadedStates.TryGetValue(parentPid, out parentLoaded);
            InheritedEngineState? parentEngineState = InheritedStateFromBackgroundVessel(parentLoaded);

            if (branchType == BranchPointType.Undock)
                CloseDockOfBackgroundUndock(parentRec, parentPid, newVesselInfos, branchUT);

            // Close parent recording: set ChildBranchPointId, close orbit segment/trajectory
            CloseParentRecording(parentRec, parentPid, bp.Id, branchUT, parentBoundaryPoint);

            // Add BranchPoint to tree
            tree.BranchPoints.Add(bp);

            // Only create a parent continuation if the parent vessel still exists.
            // If the parent was destroyed before the deferred split check ran (bug #285),
            // skip the continuation — the parent recording is already closed above with
            // ChildBranchPointId set. Creating a continuation for a dead vessel would
            // produce an empty Recording (zero points) that clutters disk and logs.
            Vessel parentVessel = FlightRecorder.FindVesselByPid(parentPid);
            int continuationCount = 0;
            // Phase 4 (Rewind-to-Staging, §5.1): track the parent continuation recording
            // outside the if-branch so the post-registration RP hook can include it as a
            // candidate controllable child if the parent is still alive and trackable.
            Recording parentContRec = null;

            // Launch-unique identity for the continuation, resolved live-first. See
            // ResolveSplitRecordingLaunchGuid for why the live vessel outranks the
            // closed segment's stored guid. Read once so the log line below can show
            // both inputs. Read only when the parent is alive, matching the gate the
            // helper applies to the continuation itself.
            string liveParentGuid;
            string stationChildId = ReserveStationHalfOrder(
                bp, parentRec, parentPid, parentVessel, newVesselInfos, childRecordings);
            parentContRec = BuildBackgroundSplitParentContinuation(
                bp, parentRec, parentPid, branchUT, parentVessel, out liveParentGuid);

            if (branchType == BranchPointType.EVA)
                StampKerbalsWhoLeft(childRecordings, kerbalNames, parentContRec?.RecordingId);

            if (parentContRec != null)
            {
                LogParentContinuationIdentity(parentContRec, parentRec, parentRecordingId, liveParentGuid);

                ReseedParentContinuationAfterSplit(
                    parentRec, parentPid, branchUT, parentBoundaryPoint, parentVessel, parentEngineState);

                continuationCount = 1;
            }
            else
            {
                ParsekLog.Info("BgRecorder",
                    $"Skipping parent continuation — parent vessel destroyed: " +
                    $"parentPid={parentPid} parentRec={parentRec.DebugName}");
            }

            // PR 3b review follow-up: when the parent vessel still exists, the
            // continuation recording (`parentContRec`) is the one that will keep
            // receiving samples for the parent's ongoing trajectory — the original
            // `parentRecordingId` was just closed by `CloseParentRecording` above
            // (its `ChildBranchPointId` is set, `ExplicitEndUT == branchUT`).
            // Anchoring debris to the closed pre-split id would render every
            // post-`branchUT` debris sample unresolvable at playback and trigger an
            // immediate "parent recording finalized" exit from `CheckDebrisTTL`.
            //
            // When no continuation was created (parent vessel destroyed at the same
            // frame as the split, the "Skipping parent continuation" branch above),
            // fall back to the original parent id — debris in that case will be
            // ended quickly by the parent-vessel-destroyed branch in CheckDebrisTTL,
            // and the closed-parent fallback is the only id available.
            string anchorParentRecordingId = parentContRec != null
                ? parentContRec.RecordingId
                : parentRecordingId;
            RegisterChildRecordingsFromSplit(childRecordings, newVesselInfos, branchUT, anchorParentRecordingId, parentEngineState,
                stationChildId);

            ParsekLog.Info("BgRecorder",
                $"Background split branch complete: bp={bp.Id} type={branchType} " +
                $"parentRecId={parentRecordingId} " +
                $"anchorParentRecId={anchorParentRecordingId} " +
                $"children={bp.ChildRecordingIds.Count} " +
                $"({continuationCount} parent continuation + {newVesselInfos.Count} new vessels)");

            // Phase 4 (Rewind-to-Staging, design §5.1 + §7.1): if the background split
            // produced >=2 controllable outputs (surviving parent continuation + each
            // newVesselInfo with hasController=true), author a RewindPoint. Mirrors
            // the active-vessel path in ParsekFlight.TryAuthorRewindPointForSplit.
            TryAuthorRewindPointForBackgroundSplit(
                bp, parentVessel, parentContRec, newVesselInfos, childRecordings);
        }

        /// <summary>
        /// Pure: the branch type of an undock on a ship nobody flies. A port that held two docked
        /// vessels writes <see cref="BranchPointType.Undock"/>, the shape the flown ship's undock
        /// writes, so every reader of a docked stay sees its end. A clicked pre-attached port has
        /// no dock before it and stays a JointBreak in both recorders.
        /// </summary>
        internal static BranchPointType BackgroundUndockBranchType(uint undockedPortPid)
        {
            return undockedPortPid != 0u ? BranchPointType.Undock : BranchPointType.JointBreak;
        }

        /// <summary>The kerbals of this frame who still exist, with their crew names beside them.</summary>
        private static List<(uint pid, string name, bool hasController)> ReadKerbalsWhoLeft(
            List<uint> kerbalPids, out List<string> crewNames)
        {
            var infos = new List<(uint pid, string name, bool hasController)>(kerbalPids.Count);
            crewNames = new List<string>(kerbalPids.Count);
            for (int i = 0; i < kerbalPids.Count; i++)
            {
                Vessel v = FlightRecorder.FindVesselByPid(kerbalPids[i]);
                if (v == null) continue;
                List<ProtoCrewMember> crew = v.GetVesselCrew();
                string vesselName = Recording.ResolveLocalizedName(v.vesselName) ?? "Unknown";
                infos.Add((v.persistentId, vesselName, true));
                crewNames.Add(crew != null && crew.Count > 0 ? crew[0].name : vesselName);
            }
            return infos;
        }

        /// <summary>
        /// Pure: gives the kerbals of a background EVA branch what the flown ship's EVA branch gives
        /// its kerbal (ParsekFlight.BuildSplitBranchData): his crew name and the ship's next leg.
        /// </summary>
        internal static void StampKerbalsWhoLeft(
            List<Recording> children, List<string> kerbalNames, string shipRecordingId)
        {
            for (int i = 0; i < children.Count && i < kerbalNames.Count; i++)
            {
                children[i].EvaCrewName = kerbalNames[i];
                children[i].ParentRecordingId = shipRecordingId;
            }
        }

        /// <summary>
        /// What the undock of a ship nobody flies ends for the supply routes, on the closing parent
        /// recording: the connection window of its dock, then the origin of a recording that
        /// started docked. The flown ship's undock does the same in the same order
        /// (ParsekFlightSplitBrancher.CreateSplitBranch).
        /// </summary>
        private void CloseDockOfBackgroundUndock(
            Recording parentRec, uint parentPid,
            List<(uint pid, string name, bool hasController)> newVesselInfos, double branchUT)
        {
            Vessel parentVessel = FlightRecorder.FindVesselByPid(parentPid);
            ConfigNode parentSnapshot = FlightRecorder.TryBackupSnapshot(parentVessel);
            var snapshots = new ConfigNode[newVesselInfos.Count + 1];
            snapshots[0] = parentSnapshot;
            Vessel other = null;
            for (int i = 0; i < newVesselInfos.Count; i++)
            {
                other = FlightRecorder.FindVesselByPid(newVesselInfos[i].pid);
                snapshots[i + 1] = FlightRecorder.TryBackupSnapshot(other);
            }

            Recording windowRec = Logistics.RouteSplitStay.TryCompleteWindowAtUndock(
                tree, parentRec, branchUT, RecordingStore.IsCommittedRecordingId, snapshots);
            ParsekLog.Info("BgRecorder",
                $"Background undock: parent={parentRec.RecordingId} parentPid={parentPid} " +
                $"ut={branchUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"newVessels={newVesselInfos.Count} dockWindowClosedOn={windowRec?.RecordingId ?? "(none)"}");

            // Two halves are needed to tell the origin from the ship that left it.
            if (newVesselInfos.Count == 1)
                Logistics.RouteSplitStay.TryBindStartDockedOrigin(
                    tree, parentRec, branchUT,
                    parentPid, AnchorDetector.TryReadLiveVesselGuid(parentVessel), parentSnapshot,
                    newVesselInfos[0].pid, AnchorDetector.TryReadLiveVesselGuid(other), snapshots[1],
                    "BgRecorder");
        }

        /// <summary>
        /// A background undock whose NEW vessel is the station (<see cref="UndockStationHalf"/>):
        /// adds that child to the tree before the parent continuation, so it has the lower tree
        /// order and the continuation, the ship, can be recorded against it. Returns the child's
        /// id, null when the parent vessel is the station, is gone, or the split is no undock into
        /// one recordable vessel.
        /// </summary>
        private string ReserveStationHalfOrder(
            BranchPoint bp,
            Recording parentRec,
            uint parentPid,
            Vessel parentVessel,
            List<(uint pid, string name, bool hasController)> newVesselInfos,
            List<Recording> childRecordings)
        {
            if (!string.Equals(bp.SplitCause, "UNDOCK", StringComparison.Ordinal)
                || parentVessel == null || childRecordings.Count != 1 || !newVesselInfos[0].hasController)
                return null;
            Vessel childVessel = FlightRecorder.FindVesselByPid(newVesselInfos[0].pid);
            if (childVessel == null)
                return null;

            UndockStationHalf.Decision station = UndockStationHalf.Decide(
                tree,
                parentRec,
                new UndockStationHalf.Half
                {
                    Snapshot = FlightRecorder.TryBackupSnapshot(parentVessel),
                    MassTonnes = parentVessel.GetTotalMass()
                },
                new UndockStationHalf.Half
                {
                    Snapshot = FlightRecorder.TryBackupSnapshot(childVessel),
                    MassTonnes = childVessel.GetTotalMass()
                },
                parentRec.StartDockedOriginRootPartUId);
            ParsekLog.Info("BgRecorder",
                $"Background undock station half: bp={bp.Id} parent={(station.SecondIsStation ? "ship" : "station")} " +
                UndockStationHalf.FormatDecision(station, parentPid, newVesselInfos[0].pid));
            return station.SecondIsStation ? AddStationChildFirst(tree, childRecordings[0]) : null;
        }

        /// <summary>
        /// Adds the station child before the parent continuation exists and takes the parent-anchor
        /// contract off it: two halves anchored to each other would close a circle.
        /// </summary>
        internal static string AddStationChildFirst(RecordingTree tree, Recording stationChild)
        {
            stationChild.ParentAnchorRecordingId = null;
            tree.AddOrReplaceRecording(stationChild);
            return stationChild.RecordingId;
        }

        /// <summary>
        /// Builds and attaches the parent continuation of a background split (null when the
        /// parent vessel is gone), stamped with the live parent's launch guid, controllers and
        /// name. <paramref name="liveParentGuid"/> is the live guid read, for the caller's log.
        /// </summary>
        private Recording BuildBackgroundSplitParentContinuation(
            BranchPoint bp,
            Recording parentRec,
            uint parentPid,
            double branchUT,
            Vessel parentVessel,
            out string liveParentGuid)
        {
            liveParentGuid = parentVessel != null
                ? AnchorDetector.TryReadLiveVesselGuid(parentVessel)
                : null;
            Recording parentContRec = TryBuildAndAttachParentContinuation(
                tree, bp, parentRec, parentPid, branchUT,
                parentVesselAlive: parentVessel != null,
                continuationRecordingId: parentVessel != null
                    ? System.Guid.NewGuid().ToString("N")
                    : null,
                liveParentGuid: liveParentGuid,
                // Pin start-of-recording controller identity for the parent continuation
                // from the live post-split parent vessel. Captures the parts that
                // stayed with the parent after the split, so a later destructive
                // crash on the continuation can be detected via identity loss.
                controllers: parentVessel != null
                    ? ControllerInfo.CaptureFromVessel(parentVessel)
                    : null,
                // The continuation records the live post-split parent vessel, so it captures
                // that vessel's current name (not a copy of the closed parent leg's name).
                liveParentName: parentVessel != null
                    ? Recording.ResolveLocalizedName(parentVessel.vesselName)
                    : null,
                liveParentSnapshot: parentVessel != null
                    ? FlightRecorder.TryBackupSnapshot(parentVessel)
                    : null);
            if (parentContRec != null)
                ParsekLog.Verbose("BgRecorder",
                    $"Parent continuation snapshot: recId={parentContRec.RecordingId} " +
                    $"hasSnapshot={(parentContRec.VesselSnapshot != null ? "true" : "false")}");
            return parentContRec;
        }

        /// <summary>
        /// Logs the parent continuation's launch guid decision (Info when the live guid
        /// conclusively differs from the continued segment's) and, when the names differ, the
        /// live vessel name it captured.
        /// </summary>
        internal static void LogParentContinuationIdentity(
            Recording parentContRec,
            Recording parentRec,
            string parentRecordingId,
            string liveParentGuid)
        {
            string parentContRecId = parentContRec.RecordingId;

            // The guid decision is a state fact the correlator later reads, so it is
            // logged with BOTH inputs. A conclusive divergence (the pid now carries a
            // DIFFERENT launch than the segment being continued) is rare and worth a
            // plain Info: the continuation follows the live vessel, and the chain then
            // correctly reads as more than one launch.
            if (VesselLaunchIdentity.GuidsConclusivelyDiffer(
                    liveParentGuid, parentRec.RecordedVesselGuid))
            {
                ParsekLog.Info("BgRecorder",
                    $"Parent continuation launch guid diverges from the continued segment: " +
                    $"recId={parentContRecId} parentRecId={parentRecordingId} " +
                    $"live={liveParentGuid} parentRecGuid={parentRec.RecordedVesselGuid} " +
                    $"stamped={parentContRec.RecordedVesselGuid} (live vessel wins)");
            }
            else
            {
                ParsekLog.Verbose("BgRecorder",
                    $"Parent continuation launch guid stamped: recId={parentContRecId} " +
                    $"guid={parentContRec.RecordedVesselGuid ?? "(none)"} " +
                    $"live={liveParentGuid ?? "(none)"} " +
                    $"parentRecGuid={parentRec.RecordedVesselGuid ?? "(none)"}");
            }

            if (!string.Equals(parentContRec.VesselName, parentRec.VesselName, StringComparison.Ordinal))
            {
                ParsekLog.Info("BgRecorder",
                    $"Parent continuation captured the live vessel name: recId={parentContRecId} " +
                    $"name='{parentContRec.VesselName}' (closed parent leg '{parentRecordingId}' " +
                    $"keeps '{parentRec.VesselName}')");
            }
        }

        /// <summary>
        /// Re-initializes background tracking for the parent continuation from the split-time
        /// pose (the boundary point, else a live sample) and arms the debris TTL when the
        /// parent is debris.
        /// </summary>
        private void ReseedParentContinuationAfterSplit(
            Recording parentRec,
            uint parentPid,
            double branchUT,
            TrajectoryPoint? parentBoundaryPoint,
            Vessel parentVessel,
            InheritedEngineState? parentEngineState)
        {
            // Re-initialize tracking state for the parent continuation.
            // Seed the continuation with the exact split-time pose so playback can
            // start from the branch boundary instead of waiting for the next sample.
            TrajectoryPoint? parentInitialPoint = parentBoundaryPoint;
            if (!parentInitialPoint.HasValue && parentVessel != null)
            {
                double sampleUT = Planetarium.GetUniversalTime();
                parentInitialPoint = CreateAbsoluteTrajectoryPointFromVessel(
                    parentVessel, sampleUT, preferRootPartSurfacePose: true);
            }
            OnVesselBackgrounded(parentPid, parentEngineState,
                initialTrajectoryPoint: parentInitialPoint);

            // Set TTL for parent continuation if it's debris
            if (parentRec.IsDebris)
            {
                debrisTTLExpiry[parentPid] = branchUT + DebrisTTLSeconds;
                ParsekLog.Info("BgRecorder",
                    $"Parent continuation is debris, TTL set: parentPid={parentPid} " +
                    $"expiry={branchUT + DebrisTTLSeconds:F1}");
            }
        }

        private List<(uint pid, string name, bool hasController)> CollectNewBackgroundSplitVessels(
            uint parentPid,
            HashSet<uint> preBreakPids)
        {
            // Find new vessel PIDs that appeared since the pre-break snapshot
            var newVesselInfos = new List<(uint pid, string name, bool hasController)>();
            int foreignOriginSkipped = 0;
            if (FlightGlobals.Vessels != null)
            {
                IReadOnlyDictionary<uint, uint> decoupleOrigins = ReadDecoupleOriginByNewPid();
                for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
                {
                    Vessel v = FlightGlobals.Vessels[i];
                    if (v == null || kerbalsWhoLeft.ContainsKey(v.persistentId)) continue;
                    BackgroundSplitScanCandidate candidate = ClassifyBackgroundSplitScanCandidate(
                        v.persistentId, parentPid, preBreakPids, tree, decoupleOrigins);
                    if (candidate == BackgroundSplitScanCandidate.ForeignOrigin)
                    {
                        foreignOriginSkipped++;
                        continue;
                    }
                    if (candidate == BackgroundSplitScanCandidate.Skip)
                        continue;

                    // Skip a piece another parent's open separation window already holds
                    // (two background parents split in one physics step).
                    uint holderPid;
                    bool holderControlled;
                    if (TryFindSeparationWindowHolding(v.persistentId, out holderPid, out holderControlled))
                    {
                        ParsekLog.Verbose("BgRecorder",
                            $"Background split scan: pid={v.persistentId} already held by the separation " +
                            $"window of parentPid={holderPid}, skipping for parentPid={parentPid}");
                        continue;
                    }

                    if (!ParsekFlight.ShouldIncludeVesselInDeferredBreakupScan(v, out string rejectReason)
                        && !IsKnownToHaveLeft(v.persistentId, parentPid, undockOriginByNewPid, decoupleOrigins))
                    {
                        ParsekLog.Verbose("BgRecorder",
                            $"Background split scan: ignoring unrelated new vessel pid={v.persistentId} " +
                            $"name='{v.vesselName ?? "<unnamed>"}' type={v.vesselType} reason={rejectReason}");
                        continue;
                    }

                    // A crewed vessel with no command module records as its own branch too;
                    // the Rewind Point hook below re-checks controllability for its slots.
                    bool hasController = ParsekFlight.ShouldRecordAsOwnBranch(v);
                    newVesselInfos.Add((v.persistentId, Recording.ResolveLocalizedName(v.vesselName) ?? "Unknown", hasController));
                }
            }

            if (foreignOriginSkipped > 0)
                ParsekLog.Info("BgRecorder",
                    $"Background split scan: skipped {foreignOriginSkipped.ToString(CultureInfo.InvariantCulture)} " +
                    $"new vessel(s) that came off another vessel (decouple origin chain never reaches " +
                    $"parentPid={parentPid})");

            return newVesselInfos;
        }

        /// <summary>
        /// Pure: whether stock itself named <paramref name="parentPid"/> as the vessel this one left,
        /// by an undock (a claw's release) or by a decouple (a claw torn off). Such a vessel is a
        /// piece of the parent also when it is a rock or carries one (recorder design 12.9.11: a
        /// rock the player lets go of gets its own recording); any other new rock is one stock
        /// spawned in the same instant and stays out.
        /// </summary>
        internal static bool IsKnownToHaveLeft(
            uint pid, uint parentPid,
            IReadOnlyDictionary<uint, uint> undockOrigins,
            IReadOnlyDictionary<uint, uint> decoupleOrigins)
        {
            uint origin;
            if (parentPid == 0u)
                return false;
            if (undockOrigins != null && undockOrigins.TryGetValue(pid, out origin) && origin == parentPid)
                return true;
            return decoupleOrigins != null && decoupleOrigins.TryGetValue(pid, out origin) && origin != 0u
                && !SegmentBoundaryLogic.IsForeignDecoupleOrigin(pid, parentPid, decoupleOrigins);
        }

        /// <summary>How the background split scan treats one live vessel.</summary>
        internal enum BackgroundSplitScanCandidate
        {
            Consider = 0,
            Skip = 1,
            ForeignOrigin = 2,
        }

        /// <summary>
        /// The per-vessel prefilter of the background split scan over the vessel's persistent id:
        /// <see cref="BackgroundSplitScanCandidate.Skip"/> for a ghost map vessel, the parent
        /// itself, a vessel that existed before the break or a background member;
        /// <see cref="BackgroundSplitScanCandidate.ForeignOrigin"/> for a piece whose decouple
        /// origin chain never reaches <paramref name="parentPid"/> (it came off another vessel in
        /// the same instant, such as the flown ship in a collision, which records it); else
        /// <see cref="BackgroundSplitScanCandidate.Consider"/>. A piece whose origin is unknown is
        /// considered, as on the focused side (<see cref="SegmentBoundaryLogic.IsForeignDecoupleOrigin"/>).
        /// Pure.
        /// </summary>
        internal static BackgroundSplitScanCandidate ClassifyBackgroundSplitScanCandidate(
            uint pid,
            uint parentPid,
            HashSet<uint> preBreakPids,
            RecordingTree tree,
            IReadOnlyDictionary<uint, uint> decoupleOriginByNewPid)
        {
            if (GhostMapPresence.IsGhostOrDroneVessel(pid)) return BackgroundSplitScanCandidate.Skip;
            if (pid == parentPid) return BackgroundSplitScanCandidate.Skip;

            // Only consider vessels that didn't exist before the break
            if (preBreakPids != null && preBreakPids.Contains(pid))
                return BackgroundSplitScanCandidate.Skip;

            // Skip vessels we're already tracking in the tree
            if (tree?.BackgroundMap != null && tree.BackgroundMap.ContainsKey(pid))
                return BackgroundSplitScanCandidate.Skip;

            if (SegmentBoundaryLogic.IsForeignDecoupleOrigin(pid, parentPid, decoupleOriginByNewPid))
                return BackgroundSplitScanCandidate.ForeignOrigin;

            return BackgroundSplitScanCandidate.Consider;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static IReadOnlyDictionary<uint, uint> ReadDecoupleOriginByNewPid()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            return flight != null ? flight.decoupleOriginByNewPid : null;
        }

        /// <summary>
        /// Phase 4 (Rewind-to-Staging): background-split analogue of
        /// <c>ParsekFlight.TryAuthorRewindPointForSplit</c>. Builds controllable
        /// child slots + a recording-resolver from the live background vessels and
        /// delegates to <see cref="RewindPointAuthor.Begin"/>.
        ///
        /// <para>
        /// Background vessels <i>are</i> in <c>FlightGlobals.Vessels</c> at split
        /// time — the joint-break physics that caused the split only fires when the
        /// vessel is loaded, so <c>rootPart</c> is accessible here just like on the
        /// active-vessel path. If the parent vessel has already been destroyed
        /// (<c>parentVessel == null</c>) the parent continuation slot is skipped;
        /// remaining controllable children still contribute.
        /// </para>
        /// </summary>
        private void TryAuthorRewindPointForBackgroundSplit(
            BranchPoint bp,
            Vessel parentVessel,
            Recording parentContRec,
            List<(uint pid, string name, bool hasController)> newVesselInfos,
            List<Recording> childRecordings)
        {
            if (bp == null)
            {
                ParsekLog.Warn("Rewind",
                    "Background split: RP skipped (bp is null) — this is a bug");
                return;
            }

            // Collect candidate (vessel, recording) pairs for controllable outputs.
            var pairs = new List<(Vessel vessel, Recording rec)>();
            var candidatePids = new List<uint>();

            if (parentVessel != null && parentContRec != null
                && ParsekFlight.IsReFlyControllableVessel(parentVessel))
            {
                pairs.Add((parentVessel, parentContRec));
                candidatePids.Add(parentVessel.persistentId);
            }

            // Children: walk newVesselInfos in parallel with childRecordings (same
            // order — BuildBackgroundSplitBranchData iterates newVesselInfos directly).
            int childCount = childRecordings != null ? childRecordings.Count : 0;
            for (int i = 0; i < childCount; i++)
            {
                if (i >= newVesselInfos.Count) break;
                var info = newVesselInfos[i];
                if (!info.hasController) continue;

                Vessel childVessel = FlightRecorder.FindVesselByPid(info.pid);
                if (childVessel == null)
                {
                    // Vessel vanished between split detection and RP hook. Skip — the
                    // RP would be unusable without a live vessel to correlate against.
                    ParsekLog.Warn("Rewind",
                        $"Background split: controllable child pid={info.pid} not in " +
                        $"FlightGlobals.Vessels at RP-hook time; skipping slot");
                    continue;
                }
                if (!ParsekFlight.IsReFlyControllableVessel(childVessel))
                {
                    ParsekLog.Verbose("Rewind",
                        $"Background split: child pid={info.pid} is recorded (crew aboard, or a released " +
                        "asteroid / comet) but not controllable; not a Re-Fly slot");
                    continue;
                }
                pairs.Add((childVessel, childRecordings[i]));
                candidatePids.Add(info.pid);
            }

            AuthorBackgroundSplitRewindPoint(bp, pairs, candidatePids);
        }

        /// <summary>
        /// The shared tail of the background rewind-point hooks: given the controllable
        /// (vessel, recording) pairs of one split, authors the rewind point when at least two
        /// are controllable.
        /// </summary>
        private static void AuthorBackgroundSplitRewindPoint(
            BranchPoint bp,
            List<(Vessel vessel, Recording rec)> pairs,
            List<uint> candidatePids)
        {
            if (!SegmentBoundaryLogic.IsMultiControllableSplit(candidatePids.Count))
            {
                ParsekLog.Info("Rewind",
                    $"Background split: single-controllable, no RP " +
                    $"(bp={bp.Id} controllable={candidatePids.Count})");
                return;
            }

            // Build ChildSlots + the recId->PID and recId->layout resolvers (same contract as
            // ParsekFlight.AuthorRewindPointFromVesselRecordings).
            var pidPairs = new List<(uint vesselPid, Recording rec)>(pairs.Count);
            for (int i = 0; i < pairs.Count; i++)
            {
                var (vessel, rec) = pairs[i];
                if (vessel == null) continue;
                pidPairs.Add((vessel.persistentId, rec));
            }
            var slots = RewindPointAuthor.BuildSlotsFromRecordings(pidPairs, null, out var ctx);

            if (slots.Count < 2)
            {
                ParsekLog.Info("Rewind",
                    $"Background split: multi-controllable classifier passed " +
                    $"({candidatePids.Count}) but slot build produced only " +
                    $"{slots.Count} entries (bp={bp.Id}); skipping RP");
                return;
            }

            ParsekLog.Info("Rewind",
                $"Background split: authoring RP (bp={bp.Id} slots={slots.Count})");

            RewindPointAuthor.Begin(bp, slots, candidatePids, ctx);
        }

        /// <summary>
        /// Closes the parent recording at a branch point: sets ChildBranchPointId, ExplicitEndUT,
        /// closes any open orbit/loaded track section, samples a final boundary point, and removes from tracking dicts.
        /// </summary>
        private void CloseParentRecording(Recording parentRec, uint parentPid, string branchPointId,
            double branchUT, TrajectoryPoint? parentBoundaryPoint = null)
        {
            parentRec.ChildBranchPointId = branchPointId;
            parentRec.ExplicitEndUT = branchUT;

            // Close parent's orbit segment if open
            BackgroundOnRailsState parentRails;
            if (onRailsStates.TryGetValue(parentPid, out parentRails) && parentRails.hasOpenOrbitSegment)
            {
                CloseOrbitSegment(parentRails, branchUT);
            }

            // Sample a final boundary point for the parent if loaded
            BackgroundVesselState parentLoaded;
            if (loadedStates.TryGetValue(parentPid, out parentLoaded))
            {
                // The parent leaves this recorder here: what a held part is in goes with it.
                FinishPartStateFlicker(parentLoaded, parentRec);
                FinishDrainValves(parentLoaded, parentRec, branchUT);
                TrimParentAtBranchBoundary(parentRec, parentLoaded, parentPid, branchUT);

                if (parentBoundaryPoint.HasValue)
                {
                    TrajectoryPoint boundary = parentBoundaryPoint.Value;
                    if (HasStructuralEventPointAtUT(parentRec, boundary.ut))
                    {
                        ParsekLog.Verbose("BgRecorder",
                            string.Format(CultureInfo.InvariantCulture,
                                "CloseParentRecording: structural boundary already recorded " +
                                "parentPid={0} recId={1} ut={2:R}",
                                parentPid,
                                parentRec.RecordingId,
                                boundary.ut));
                    }
                    else
                    {
                        ApplyTrajectoryPointToRecording(parentRec, boundary);
                    }
                }
                else
                {
                    Vessel parentVessel = FlightRecorder.FindVesselByPid(parentPid);
                    if (parentVessel != null)
                    {
                        SampleBoundaryPoint(parentVessel, parentRec, branchUT);
                    }
                }

                CloseBackgroundTrackSection(parentLoaded, branchUT);
                FlushTrackSectionsToRecording(parentLoaded, parentRec);
            }

            // Remove parent from BackgroundMap (it has branched, no longer a live recording)
            tree.BackgroundMap.Remove(parentPid);
            onRailsStates.Remove(parentPid);
            loadedStates.Remove(parentPid);
            railsSpanPartStates.Remove(parentPid);
            debrisTTLExpiry.Remove(parentPid);
            finalizationCaches.Remove(parentPid);
        }

        // Walks rec.Points in reverse, breaking once we step earlier than
        // (ut - tolerance). Relies on Points being sorted ascending by ut —
        // every callsite (CloseParentRecording, the structural-event helpers)
        // appends in UT order, and TrimParentAtBranchBoundary preserves that
        // ordering by removing tail entries only. If a future caller appends
        // out of order, this scan will exit too early and miss matches.
        private static bool HasStructuralEventPointAtUT(Recording rec, double ut)
        {
            if (rec?.Points == null) return false;
            for (int i = rec.Points.Count - 1; i >= 0; i--)
            {
                TrajectoryPoint point = rec.Points[i];
                if (Math.Abs(point.ut - ut) > BranchBoundaryUTTolerance)
                {
                    if (point.ut < ut) break;
                    continue;
                }

                if (((TrajectoryPointFlags)point.flags & TrajectoryPointFlags.StructuralEventSnapshot) != 0)
                    return true;
            }

            return false;
        }

        private static void TrimParentAtBranchBoundary(
            Recording parentRec, BackgroundVesselState parentLoaded, uint parentPid, double branchUT)
        {
            int flatRemoved = TrimTrajectoryPointsAfterUT(parentRec?.Points, branchUT);
            int sectionFramesRemoved = 0;
            int bodyFixedFramesRemoved = 0;
            if (parentLoaded != null && parentLoaded.trackSectionActive)
            {
                // Trim the section frames and keep the per-section warp-flag list
                // index-aligned with them in one step (see the helper for why).
                sectionFramesRemoved = TrimSectionFramesAndWarpFlagsAfterUT(
                    parentLoaded.currentTrackSection.frames,
                    parentLoaded.sectionFrameWarpFlags,
                    branchUT);
                bodyFixedFramesRemoved = TrimTrajectoryPointsAfterUT(
                    parentLoaded.currentTrackSection.bodyFixedFrames, branchUT);
                if (sectionFramesRemoved > 0 || bodyFixedFramesRemoved > 0)
                    RecomputeCurrentTrackSectionAltitudeRange(parentLoaded);
            }

            int removed = flatRemoved + sectionFramesRemoved + bodyFixedFramesRemoved;
            if (removed == 0) return;

            if (parentRec != null)
            {
                parentRec.MarkFilesDirty();
                parentRec.CachedStats = null;
                parentRec.CachedStatsPointCount = 0;
            }

            ParsekLog.Warn("BgRecorder",
                string.Format(CultureInfo.InvariantCulture,
                    "CloseParentRecording: trimmed post-branch parent samples " +
                    "parentPid={0} recId={1} branchUT={2:R} flatRemoved={3} " +
                    "sectionFramesRemoved={4} bodyFixedFramesRemoved={5}",
                    parentPid,
                    parentRec?.RecordingId ?? "<null>",
                    branchUT,
                    flatRemoved,
                    sectionFramesRemoved,
                    bodyFixedFramesRemoved));
        }

        private static int TrimTrajectoryPointsAfterUT(List<TrajectoryPoint> points, double maxUT)
        {
            if (points == null || points.Count == 0) return 0;

            int removed = 0;
            double limit = maxUT + BranchBoundaryUTTolerance;
            for (int i = points.Count - 1; i >= 0; i--)
            {
                if (points[i].ut <= limit) continue;
                points.RemoveAt(i);
                removed++;
            }

            return removed;
        }

        /// <summary>
        /// Trims a section's <paramref name="frames"/> after <paramref name="maxUT"/>
        /// and truncates the index-aligned <paramref name="warpFlags"/> list back to
        /// the new frame count, restoring the 1:1 alignment the sparse-sampling
        /// per-gap classifier relies on.
        ///
        /// Frames are appended in UT order, so <see cref="TrimTrajectoryPointsAfterUT"/>
        /// removes a contiguous post-<paramref name="maxUT"/> tail; truncating the
        /// flags down to <c>frames.Count</c> drops the warp flags for exactly those
        /// removed tail samples. Without this the flags list stays longer than frames
        /// for the rest of the section's life and
        /// <see cref="FlightRecorder.ComputeSectionGapStats"/> falls back to its
        /// length-mismatch path (every gap counted as 1x =&gt; over-WARN) instead of
        /// per-gap warp classification. Mirrors the active-side
        /// <see cref="FlightRecorder.TrimRecordingToUT"/> lockstep trim.
        ///
        /// Pure (no recorder/Unity state) for direct unit testing. Returns the number
        /// of frames removed.
        /// </summary>
        internal static int TrimSectionFramesAndWarpFlagsAfterUT(
            List<TrajectoryPoint> frames, List<bool> warpFlags, double maxUT)
        {
            int framesRemoved = TrimTrajectoryPointsAfterUT(frames, maxUT);
            if (framesRemoved > 0 && warpFlags != null)
            {
                int frameCount = frames?.Count ?? 0;
                if (warpFlags.Count > frameCount)
                    warpFlags.RemoveRange(frameCount, warpFlags.Count - frameCount);
            }

            return framesRemoved;
        }

        private static void RecomputeCurrentTrackSectionAltitudeRange(BackgroundVesselState state)
        {
            if (state == null)
                return;

            if (state.currentTrackSection.frames == null
                || state.currentTrackSection.frames.Count == 0)
            {
                state.currentTrackSection.minAltitude = float.NaN;
                state.currentTrackSection.maxAltitude = float.NaN;
                return;
            }

            float min = float.NaN;
            float max = float.NaN;
            for (int i = 0; i < state.currentTrackSection.frames.Count; i++)
            {
                double altitude = state.currentTrackSection.frames[i].altitude;
                if (double.IsNaN(altitude)) continue;
                if (float.IsNaN(min) || altitude < min)
                    min = (float)altitude;
                if (float.IsNaN(max) || altitude > max)
                    max = (float)altitude;
            }

            state.currentTrackSection.minAltitude = min;
            state.currentTrackSection.maxAltitude = max;
        }

        /// <summary>
        /// What a recording born at a branch reads once off its live vessel: the snapshots, the
        /// start resources, inventory and crew, the controllers and the launch guid.
        /// </summary>
        private static void CaptureChildStartState(Recording child, Vessel childVessel)
        {
            child.VesselSnapshot = FlightRecorder.TryBackupSnapshot(childVessel);
            child.GhostVisualSnapshot = child.VesselSnapshot != null
                ? child.VesselSnapshot.CreateCopy() : null;
            child.StartResources = VesselSnapshotOps.ExtractResourceManifest(child.VesselSnapshot);
            int bgChildInvSlots;
            child.StartInventory = VesselSnapshotOps.ExtractInventoryManifest(child.VesselSnapshot, out bgChildInvSlots);
            child.StartInventorySlots = bgChildInvSlots;
            child.StartCrew = VesselSpawner.ExtractCrewManifest(child.VesselSnapshot);
            // Pin start-of-recording controller identity from the live child vessel
            // at split moment. Forwarded by Recording copy/clone paths so a later
            // BG go-on-rails identity-loss check can detect destructive crash.
            child.Controllers = ControllerInfo.CaptureFromVessel(childVessel);
            // Launch-unique identity from the CHILD's own live vessel. A split child
            // is a NEW KSP vessel with a fresh Vessel.id, so the parent's guid is
            // never a valid answer here - inheriting it would assert that the child
            // and the parent are one launch, which is the opposite of what the split
            // just established. The fallback is the child's OWN snapshot `pid`, the
            // same value the RecordingSidecarStore load-time backfill would have read
            // (doing it here means the guid exists before the first save, which is
            // what the recovery correlator's corroboration needs).
            child.RecordedVesselGuid = ResolveSplitRecordingLaunchGuid(
                AnchorDetector.TryReadLiveVesselGuid(childVessel),
                VesselLaunchIdentity.TryReadVesselGuid(child.VesselSnapshot));
            ParsekLog.Verbose("BgRecorder",
                $"Captured snapshot for child vessel: pid={child.VesselPersistentId} " +
                $"name='{child.VesselName}' hasSnapshot={child.VesselSnapshot != null} " +
                $"startResources={child.StartResources?.Count ?? 0} type(s) " +
                $"startInventory={child.StartInventory?.Count ?? 0} item(s) " +
                $"startCrew={child.StartCrew?.Count ?? 0} trait(s) " +
                $"controllers={child.Controllers?.Count ?? 0} part(s) " +
                $"launchGuid={child.RecordedVesselGuid ?? "(none)"}");
        }

        /// <summary>
        /// Registers child recordings from a vessel split: captures snapshots, adds to tree
        /// and BackgroundMap, initializes tracking state, and sets TTL for debris children.
        ///
        /// Per plan §3b §"Primary creation sites — invocation and ordering" (PR 3b),
        /// `IsDebris` and the <see cref="Recording.ParentAnchorRecordingId"/> contract
        /// are set on the Recording BEFORE <see cref="RecordingTree.AddOrReplaceRecording"/>
        /// and BEFORE <see cref="OnVesselBackgrounded"/>. The seed-point orchestration in
        /// <see cref="InitializeLoadedState"/> reads these fields to decide whether to open
        /// the first track section as Relative-to-parent or as Absolute.
        /// </summary>
        private void RegisterChildRecordingsFromSplit(
            List<Recording> childRecordings,
            List<(uint pid, string name, bool hasController)> newVesselInfos,
            double branchUT,
            string parentRecordingId,
            InheritedEngineState? inherited = null,
            string stationChildId = null)
        {
            // Capture vessel snapshots so ghosts can be built during playback
            // (without snapshots, GhostVisualBuilder returns null → no ghost appears).
            for (int i = 0; i < childRecordings.Count; i++)
            {
                var child = childRecordings[i];

                // Stamp IsDebris + ParentAnchorRecordingId BEFORE the tree write and the
                // OnVesselBackgrounded dispatch so InitializeLoadedState can read the contract
                // and open the first track section as Relative-to-parent. The helper is
                // caller-decides since the controlled-child extension: both debris
                // (IsDebris=true) and controlled-decoupled children (IsDebris=false) receive
                // the same parent-anchor surface while close to the parent.
                bool hasController = newVesselInfos[i].hasController;
                child.IsDebris = !hasController;
                if (!string.Equals(child.RecordingId, stationChildId, StringComparison.Ordinal))
                    Recording.ApplyParentAnchorContract(child, parentRecordingId);
                if (!string.IsNullOrEmpty(child.ParentAnchorRecordingId))
                {
                    string population = child.IsDebris ? "debris" : "controlled-child";
                    ParsekLog.Verbose("BgRecorder",
                        $"Parent-anchor contract applied at split: childRecId={child.RecordingId} " +
                        $"childPid={child.VesselPersistentId} population={population} " +
                        $"parentRecId={parentRecordingId ?? "(none)"}");
                }

                // Capture snapshot for ghost building — the vessel is still loaded at this point
                Vessel childVessel = FlightRecorder.FindVesselByPid(child.VesselPersistentId);
                if (childVessel != null)
                {
                    CaptureChildStartState(child, childVessel);
                }
                else
                {
                    ParsekLog.Warn("BgRecorder",
                        $"Could not capture snapshot for child vessel: pid={child.VesselPersistentId} " +
                        $"name='{child.VesselName}' — vessel not found, ghost will not render");
                }

                tree.AddOrReplaceRecording(child);
                tree.BackgroundMap[child.VesselPersistentId] = child.RecordingId;

                // Initialize tracking state for new child vessel. This check runs
                // one frame after the joint break, so any child seed captured here
                // must use the actual sample UT rather than the earlier branchUT.
                double sampleUT = Planetarium.GetUniversalTime();
                TrajectoryPoint? childInitialPoint = childVessel != null
                    ? (TrajectoryPoint?)CreateAbsoluteTrajectoryPointFromVessel(
                        childVessel, sampleUT, preferRootPartSurfacePose: true)
                    : null;
                // Debris child: TTL keyed on branch UT, set before the hand-off so
                // OnVesselBackgrounded finds it and does not re-arm it from the tree.
                if (!hasController)
                    debrisTTLExpiry[child.VesselPersistentId] = branchUT + DebrisTTLSeconds;
                OnVesselBackgrounded(child.VesselPersistentId, inherited,
                    initialTrajectoryPoint: childInitialPoint);

                if (!hasController)
                {
                    ParsekLog.Info("BgRecorder",
                        $"Child recording created (debris, TTL={DebrisTTLSeconds:F0}s): " +
                        $"recId={child.RecordingId} vesselPid={child.VesselPersistentId} " +
                        $"name='{child.VesselName}' parentRecId={parentRecordingId ?? "(none)"}");
                }
                else
                {
                    // Controlled child: no TTL
                    ParsekLog.Info("BgRecorder",
                        $"Child recording created (controlled, no TTL): " +
                        $"recId={child.RecordingId} vesselPid={child.VesselPersistentId} " +
                        $"name='{child.VesselName}'");
                }
            }
        }

        /// <summary>
        /// The launch guid a recording created AT A BACKGROUND SPLIT carries. Pure; the two
        /// live call sites differ only in what they pass.
        ///
        /// <para>
        /// <b>Live-first, and that ordering is the point.</b>
        /// <see cref="Recording.RecordedVesselGuid"/> names the launch of the vessel THIS
        /// recording records, and a split recording records the vessel that exists after the
        /// split. The parent CONTINUATION passes the live post-split parent vessel's guid
        /// with the closed pre-split segment's stored guid as the fallback: in the ordinary
        /// case they are the same value and the chain therefore reads as ONE launch, which
        /// is what the recovery correlator's positive corroboration requires
        /// (<c>RecoveryPickAmbiguity.ClassifySurvivorLaunches</c>). In the pid-reuse case
        /// they differ, and the live vessel must win - stamping the continued segment's guid
        /// onto a recording of a DIFFERENT launch would assert "one launch" falsely, and the
        /// XP leg would then write an irreversible row against a wrong pick. Preferring the
        /// stored guid is fail-open in exactly the direction stage 2 exists to close.
        /// </para>
        ///
        /// <para>
        /// The split CHILD is a NEW KSP vessel with a fresh <c>Vessel.id</c>, so it passes
        /// its own live guid with its own snapshot's <c>pid</c> as the fallback and NEVER the
        /// parent's - see the call site in <c>RegisterChildRecordingsFromSplit</c>.
        /// </para>
        ///
        /// <para>
        /// Returns null when neither input is usable (the recording then behaves exactly as
        /// every pre-guid recording does: <c>VesselLaunchIdentity</c> degrades to pid-only).
        /// </para>
        /// </summary>
        internal static string ResolveSplitRecordingLaunchGuid(
            string liveVesselGuid, string fallbackGuid)
        {
            if (!string.IsNullOrEmpty(liveVesselGuid))
                return liveVesselGuid;
            return string.IsNullOrEmpty(fallbackGuid) ? null : fallbackGuid;
        }

        /// <summary>
        /// Pure static method: the bug #285 parent-continuation decision and the tree
        /// wiring that follows it. Returns null when the parent vessel is gone (the parent
        /// recording is already closed with ChildBranchPointId set; a continuation for a
        /// dead vessel would be an empty Recording that clutters disk and logs); otherwise
        /// builds the continuation, inserts it as the FIRST child of the branch point,
        /// registers it on the tree and re-points BackgroundMap[parentPid] at it.
        /// Every live-scene input (the alive verdict, the fresh id, the live launch guid,
        /// the captured controllers) is supplied by the caller so the decision is testable
        /// without Unity.
        /// </summary>
        internal static Recording TryBuildAndAttachParentContinuation(
            RecordingTree tree, BranchPoint bp, Recording parentRec, uint parentPid,
            double branchUT, bool parentVesselAlive, string continuationRecordingId,
            string liveParentGuid, List<ControllerInfo> controllers,
            string liveParentName = null, ConfigNode liveParentSnapshot = null)
        {
            if (!parentVesselAlive) return null;

            // Create a continuation recording for the parent vessel itself
            // (it keeps existing with potentially fewer parts).
            // The continuation stays at the same Generation as the parent - it's
            // the same logical vessel, just with fewer parts. Only spinoff children
            // get parentGeneration + 1.
            // NOTE: the cap above this point returns for a plain-debris parent at
            // Generation >= MaxRecordingGeneration; a controllable parent records every
            // breakup, so its continuation keeps whatever generation it has.
            var parentContRec = new Recording
            {
                RecordingId = continuationRecordingId,
                TreeId = tree.Id,
                VesselPersistentId = parentPid,
                VesselName = ResolveParentContinuationName(liveParentName, parentRec.VesselName),
                ParentBranchPointId = bp.Id,
                ExplicitStartUT = branchUT,
                IsDebris = parentRec.IsDebris,
                // Forward-compat propagation (plan Decision section 10): MaxRecordingGeneration=1
                // means parent continuations of *debris* recordings are never created
                // today, but if Step 4a raises the cap, the contract must already be in
                // place - see plan section "`IsDebris` propagation surface" site #8.
                ParentAnchorRecordingId = parentRec.ParentAnchorRecordingId,
                Generation = parentRec.Generation,
                Controllers = controllers,
                // Launch-unique identity, stamped AT THE WRITE SITE rather than left to
                // the RecordingSidecarStore load-time backfill, which can only read a
                // VesselSnapshot and the capture of one can fail. A
                // guid-less continuation chained to a stamped pre-split segment is a
                // MIXED survivor set at the recovery correlator, which reads
                // corroboration=unknown-launch-guid and makes the KERBAL XP leg refuse an
                // ordinary single-launch recovery
                // (KERBAL-XP-RECOVERY-PICK-IS-NAME-AND-UT-ONLY stage 2).
                RecordedVesselGuid = ResolveSplitRecordingLaunchGuid(
                    liveParentGuid, parentRec.RecordedVesselGuid),
                // The parent as it is after the split; without it the ghost is a plain sphere.
                GhostVisualSnapshot = liveParentSnapshot,
                VesselSnapshot = liveParentSnapshot != null ? liveParentSnapshot.CreateCopy() : null
            };
            // Recorded: the live parent's name; without one the continuation copies the
            // parent leg's recorded name (its display name may be a later decision's).
            parentContRec.RecordedVesselName =
                ResolveParentContinuationName(liveParentName, parentRec.RecordedName);
            bp.ChildRecordingIds.Insert(0, continuationRecordingId);
            tree.AddOrReplaceRecording(parentContRec);
            tree.BackgroundMap[parentPid] = continuationRecordingId;
            return parentContRec;
        }

        /// <summary>
        /// Pure: the name a background parent continuation captures. A new leg captures its
        /// vessel's CURRENT name, so the continuation reads the live post-split parent vessel
        /// (the vessel it records) rather than copying the closed parent leg's stored name:
        /// stock may have renamed the parent after the split, and a copied name would carry
        /// the old one onto a leg recorded after the rename. Falls back to the stored name only
        /// when no live name is available.
        /// </summary>
        internal static string ResolveParentContinuationName(string liveParentName, string storedParentName)
        {
            return !string.IsNullOrEmpty(liveParentName) ? liveParentName : storedParentName;
        }

        /// <summary>
        /// Pure static method: creates a BranchPoint and child Recording objects for a
        /// background vessel split. Testable without Unity.
        /// The parent vessel may get a continuation recording (added by the caller
        /// if the parent vessel still exists — see bug #285);
        /// this method creates recordings for the NEW child vessels only.
        /// Children inherit Generation = parentGeneration + 1. The cascade-depth cap
        /// is NOT applied here — the caller (HandleBackgroundVesselSplit) decides
        /// whether to invoke this method based on ShouldSkipForCascadeCap.
        /// </summary>
        internal static (BranchPoint bp, List<Recording> childRecordings)
            BuildBackgroundSplitBranchData(
                string parentRecordingId, string treeId, double branchUT,
                BranchPointType branchType, uint parentVesselPid,
                List<(uint pid, string name, bool hasController)> newVesselInfos,
                int parentGeneration = 0,
                string splitCause = "DECOUPLE")
        {
            string bpId = System.Guid.NewGuid().ToString("N");

            var bp = new BranchPoint
            {
                Id = bpId,
                UT = branchUT,
                Type = branchType,
                ParentRecordingIds = new List<string> { parentRecordingId },
                ChildRecordingIds = new List<string>(),
                SplitCause = splitCause
            };

            var childRecordings = new List<Recording>(newVesselInfos.Count);
            for (int i = 0; i < newVesselInfos.Count; i++)
            {
                string childId = System.Guid.NewGuid().ToString("N");
                bp.ChildRecordingIds.Add(childId);

                var child = new Recording
                {
                    RecordingId = childId,
                    TreeId = treeId,
                    VesselPersistentId = newVesselInfos[i].pid,
                    VesselName = newVesselInfos[i].name,
                    RecordedVesselName = newVesselInfos[i].name,
                    ParentBranchPointId = bpId,
                    ExplicitStartUT = branchUT,
                    IsDebris = !newVesselInfos[i].hasController,
                    Generation = parentGeneration + 1
                };
                // PR 3b: stamp the debris parent-anchor contract on the new
                // child Recording adjacent to the IsDebris assignment. String
                // overload because this static factory is invoked with the
                // parent recording id.
                //
                // PR 3b review follow-up note (intentional double-application):
                // RegisterChildRecordingsFromSplit on the live path re-stamps
                // the contract a moment later, AFTER `parentContRec` is created,
                // using the continuation's recording id so the debris anchors to
                // the still-open continuation rather than the closed pre-split
                // parent. Stamping here too is harmless (idempotent) and serves
                // two purposes: (1) it preserves the propagation invariant for
                // test fixtures that call this static factory without going
                // through RegisterChildRecordingsFromSplit; (2) it keeps the
                // contract local to "primary creation sites" per plan §"`IsDebris`
                // propagation surface" — a future caller that bypasses
                // RegisterChildRecordingsFromSplit still gets a contract-stamped
                // debris recording (pointing at the original parent id, which
                // is the right answer when no continuation exists).
                Recording.ApplyParentAnchorContract(child, parentRecordingId);
                childRecordings.Add(child);
            }

            return (bp, childRecordings);
        }

        /// <summary>
        /// Checks debris TTL expiry for all tracked debris vessels.
        /// Called once per frame from Update(). When a debris vessel's TTL has expired,
        /// its recording is finalized and tracking state is cleaned up.
        /// Also checks for destroyed/out-of-bubble vessels. The verdict per entry is
        /// <see cref="ClassifyDebrisTtlEntry"/>; this method gathers its live inputs, logs
        /// the reason and ends the recording. Returns the vessel pids whose recordings it
        /// ended this call (empty when none), so the flight host can drop state that still
        /// points at them.
        /// </summary>
        internal List<uint> CheckDebrisTTL(double currentUT)
        {
            var endedPids = new List<uint>();
            if (debrisTTLExpiry.Count == 0) return endedPids;

            // Collect expired entries (can't modify dict during iteration)
            List<(uint vesselPid, BackgroundRecordingEndReason reason)> expired = null;

            foreach (var kvp in debrisTTLExpiry)
            {
                uint vesselPid = kvp.Key;
                double expiry = kvp.Value;

                if (double.IsNaN(expiry)) continue; // no TTL

                Vessel v = FlightRecorder.FindVesselByPid(vesselPid);

                // Parent-anchor inputs (PR 3b, Decision section 10). Legacy debris with no
                // ParentAnchorRecordingId keeps the debris-only checks.
                bool hasParentAnchor = false;
                bool parentRecordingFound = false;
                bool parentRecordingClosed = false;
                bool parentVesselFound = false;
                bool parentVesselLoaded = false;
                bool parentVesselPacked = false;
                Recording childRec = null;
                Recording parentRec = null;
                string childRecId;
                if (v != null
                    && tree != null
                    && tree.BackgroundMap != null
                    && tree.BackgroundMap.TryGetValue(vesselPid, out childRecId)
                    && tree.Recordings != null
                    && tree.Recordings.TryGetValue(childRecId, out childRec)
                    && !string.IsNullOrEmpty(childRec.ParentAnchorRecordingId))
                {
                    hasParentAnchor = true;
                    parentRecordingFound = tree.Recordings.TryGetValue(
                        childRec.ParentAnchorRecordingId, out parentRec);
                    if (parentRecordingFound)
                    {
                        // Do NOT regress to parentRec.ExplicitEndUT < currentUT: active
                        // background recordings update ExplicitEndUT only at sample
                        // boundaries, so that signal lags by the sample interval (see
                        // DebrisParentStateGate).
                        parentRecordingClosed =
                            DebrisParentStateGate.IsParentRecordingClosedOrSuperseded(parentRec, tree);
                        if (!parentRecordingClosed)
                        {
                            // Launch-matched lookup: a preserved relaunch of the same craft
                            // carries the craft-baked pid of the parent, and treating it as the
                            // live parent would keep a debris recording anchored to a stranger.
                            Vessel parentVessel = FlightRecorder.FindLaunchMatchedVesselForRecording(parentRec);
                            parentVesselFound = parentVessel != null;
                            parentVesselLoaded = parentVessel != null && parentVessel.loaded;
                            parentVesselPacked = parentVessel != null && parentVessel.packed;
                        }
                    }
                }

                BackgroundRecordingEndReason? verdict = ClassifyDebrisTtlEntry(
                    currentUT, expiry,
                    vesselFound: v != null,
                    vesselLoaded: v != null && v.loaded,
                    hasParentAnchor: hasParentAnchor,
                    parentRecordingFound: parentRecordingFound,
                    parentRecordingClosed: parentRecordingClosed,
                    parentVesselFound: parentVesselFound,
                    parentVesselLoaded: parentVesselLoaded,
                    parentVesselPacked: parentVesselPacked);

                if (!verdict.HasValue)
                {
                    if (hasParentAnchor && parentVesselFound
                        && (parentVesselPacked || !parentVesselLoaded))
                    {
                        // Owner ruling Q12 (2026-11-18): time warp puts the parent on rails,
                        // and the debris keeps recording until its own time limit.
                        ParsekLog.VerboseRateLimited("BgRecorder",
                            "debris-ttl-parent-on-rails|" + vesselPid.ToString(CultureInfo.InvariantCulture),
                            $"Debris TTL: parent on rails, debris keeps recording to its time limit: " +
                            $"parentRecId={childRec?.ParentAnchorRecordingId ?? "(none)"} " +
                            $"parentLoaded={parentVesselLoaded} parentPacked={parentVesselPacked} " +
                            $"childPid={vesselPid} " +
                            $"expiry={expiry.ToString("F1", CultureInfo.InvariantCulture)} " +
                            $"currentUT={currentUT.ToString("F1", CultureInfo.InvariantCulture)}",
                            5.0);
                    }
                    continue;
                }

                if (expired == null)
                    expired = new List<(uint vesselPid, BackgroundRecordingEndReason reason)>();
                expired.Add((vesselPid, verdict.Value));
                LogDebrisTtlEnd(verdict.Value, vesselPid, expiry, currentUT, childRec, parentRec);
            }

            if (expired == null) return endedPids;

            for (int i = 0; i < expired.Count; i++)
            {
                EndDebrisRecording(expired[i].vesselPid, currentUT, expired[i].reason);
                endedPids.Add(expired[i].vesselPid);
            }
            return endedPids;
        }

        /// <summary>
        /// Pure verdict for one debris TTL entry, checked in this order: a vessel that is gone
        /// ends (destroyed or despawned); the time limit ends it; a debris vessel that left the
        /// physics bubble ends; then, for debris carrying the parent-anchor contract, a parent
        /// recording missing from the tree, a parent recording that is no longer being written
        /// (<see cref="DebrisParentStateGate"/>), and a parent vessel that is gone end it. A
        /// parent vessel on rails (packed by time warp, or unloaded) does NOT end it: owner
        /// ruling Q12 (2026-11-18) keeps debris recording to its time limit while the player
        /// warps, and an on-rails debris records through the background on-rails state.
        /// Null means keep recording.
        /// </summary>
        internal static BackgroundRecordingEndReason? ClassifyDebrisTtlEntry(
            double currentUT,
            double expiryUT,
            bool vesselFound,
            bool vesselLoaded,
            bool hasParentAnchor,
            bool parentRecordingFound,
            bool parentRecordingClosed,
            bool parentVesselFound,
            bool parentVesselLoaded,
            bool parentVesselPacked)
        {
            if (double.IsNaN(expiryUT)) return null;
            if (!vesselFound) return BackgroundRecordingEndReason.VesselDestroyedOrDespawned;
            if (currentUT >= expiryUT) return BackgroundRecordingEndReason.TtlExpired;
            if (!vesselLoaded) return BackgroundRecordingEndReason.LeftPhysicsBubble;
            if (!hasParentAnchor) return null;
            if (!parentRecordingFound) return BackgroundRecordingEndReason.ParentRecordingMissing;
            if (parentRecordingClosed) return BackgroundRecordingEndReason.ParentRecordingClosedOrSuperseded;
            if (!parentVesselFound) return BackgroundRecordingEndReason.ParentVesselDestroyed;
            return null;
        }

        private static void LogDebrisTtlEnd(
            BackgroundRecordingEndReason reason,
            uint vesselPid,
            double expiry,
            double currentUT,
            Recording childRec,
            Recording parentRec)
        {
            switch (reason)
            {
                case BackgroundRecordingEndReason.VesselDestroyedOrDespawned:
                    ParsekLog.Info("BgRecorder",
                        $"Debris TTL: vessel destroyed/despawned, ending recording: " +
                        $"vesselPid={vesselPid}");
                    break;
                case BackgroundRecordingEndReason.TtlExpired:
                    ParsekLog.Info("BgRecorder",
                        $"Debris TTL expired, ending recording: " +
                        $"vesselPid={vesselPid} expiry={expiry:F1} currentUT={currentUT:F1}");
                    break;
                case BackgroundRecordingEndReason.LeftPhysicsBubble:
                    ParsekLog.Info("BgRecorder",
                        $"Debris TTL: vessel left physics bubble, ending recording: " +
                        $"vesselPid={vesselPid}");
                    break;
                case BackgroundRecordingEndReason.ParentRecordingMissing:
                    ParsekLog.Info("BgRecorder",
                        $"Debris TTL: parent recording missing from tree, ending: " +
                        $"parentRecId={childRec?.ParentAnchorRecordingId} childPid={vesselPid}");
                    break;
                case BackgroundRecordingEndReason.ParentRecordingClosedOrSuperseded:
                    bool parentClosedAtSplit = !string.IsNullOrEmpty(parentRec?.ChildBranchPointId);
                    ParsekLog.Info("BgRecorder",
                        $"Debris TTL: parent recording closed/superseded, ending recording: " +
                        $"parentRecId={childRec?.ParentAnchorRecordingId} " +
                        $"parentClosedAtSplit={parentClosedAtSplit} " +
                        $"currentUT={currentUT.ToString("F2", CultureInfo.InvariantCulture)} " +
                        $"childPid={vesselPid}");
                    break;
                default:
                    ParsekLog.Info("BgRecorder",
                        $"Debris TTL: parent vessel gone, ending recording: " +
                        $"parentRecId={childRec?.ParentAnchorRecordingId} " +
                        $"parentPid={parentRec?.VesselPersistentId ?? 0u} " +
                        $"reason={reason} childPid={vesselPid}");
                    break;
            }
        }

        /// <summary>
        /// The debris lifetime read from the recording tree, so it follows a debris recording
        /// wherever it is recorded (owner ruling Q13, 2026-11-18: switching to a falling debris
        /// piece changes nothing; it stays debris and ends 60 s after it separated). This
        /// recorder keeps its own per-vessel deadline (<c>debrisTTLExpiry</c>) while it records
        /// the piece; when the active recorder takes the piece over (a promotion, a
        /// switch-continuation segment) the deadline is re-derived here, and it is re-armed from
        /// here when the piece comes back to the background.
        ///
        /// <para>
        /// The separation is the branch point the debris lineage starts at: the recording's
        /// parent branch point, walking up through
        /// <see cref="BranchPointType.VesselSwitchContinuation"/> points (a switch onto the piece
        /// is an observation boundary, not a separation). Every debris creation site keys its
        /// deadline on that point's UT: the background split (<c>branchUT</c>), the focused
        /// breakup (<c>breakupBp.UT</c>) and the background debris parent continuation.
        /// </para>
        ///
        /// Pure: false (with a reason) for a recording that is not debris, has no separation
        /// branch point in <paramref name="tree"/>, or whose lineage cannot be walked.
        /// </summary>
        internal static bool TryResolveDebrisExpiryUT(
            Recording rec,
            RecordingTree tree,
            out double expiryUT,
            out string separationBranchPointId,
            out string reason)
        {
            expiryUT = double.NaN;
            separationBranchPointId = null;
            if (rec == null)
            {
                reason = "no-recording";
                return false;
            }
            if (!rec.IsDebris)
            {
                reason = "not-debris";
                return false;
            }
            if (tree?.BranchPoints == null || tree.Recordings == null)
            {
                reason = "no-tree";
                return false;
            }

            Recording current = rec;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            for (int hop = 0; hop < MaxDebrisLineageHops; hop++)
            {
                string bpId = current.ParentBranchPointId;
                if (string.IsNullOrEmpty(bpId) || !visited.Add(bpId))
                {
                    reason = string.IsNullOrEmpty(bpId) ? "no-separation-branch-point" : "lineage-cycle";
                    return false;
                }

                BranchPoint bp = null;
                for (int i = 0; i < tree.BranchPoints.Count; i++)
                {
                    BranchPoint candidate = tree.BranchPoints[i];
                    if (candidate != null && string.Equals(candidate.Id, bpId, StringComparison.Ordinal))
                    {
                        bp = candidate;
                        break;
                    }
                }
                if (bp == null)
                {
                    reason = "branch-point-missing";
                    return false;
                }

                if (bp.Type != BranchPointType.VesselSwitchContinuation)
                {
                    if (double.IsNaN(bp.UT) || double.IsInfinity(bp.UT))
                    {
                        reason = "branch-point-ut-invalid";
                        return false;
                    }
                    expiryUT = bp.UT + DebrisTTLSeconds;
                    separationBranchPointId = bp.Id;
                    reason = "separation";
                    return true;
                }

                string parentId = bp.ParentRecordingIds != null && bp.ParentRecordingIds.Count > 0
                    ? bp.ParentRecordingIds[0]
                    : null;
                Recording parent;
                if (string.IsNullOrEmpty(parentId) || !tree.Recordings.TryGetValue(parentId, out parent)
                    || parent == null)
                {
                    reason = "continuation-parent-missing";
                    return false;
                }
                current = parent;
            }

            reason = "lineage-too-deep";
            return false;
        }

        private const int MaxDebrisLineageHops = 64;

        internal static string FormatDebrisUT(double ut)
            => ut.ToString("F1", CultureInfo.InvariantCulture);

        /// <summary>
        /// Re-arms the debris time limit of a debris recording handed (back) to the background
        /// recorder when it holds none: a debris piece the player switched to and away from
        /// again (the promotion cancelled the background entry), or any other hand-off. The
        /// limit is read from the tree (<see cref="TryResolveDebrisExpiryUT"/>), so it is the same 60 s
        /// from the separation the piece had before (owner ruling Q13). A lifetime already
        /// over ends the recording on the next <see cref="CheckDebrisTTL"/>. A fresh split
        /// child sets its own entry right after this with the same value.
        /// </summary>
        private void ArmDebrisLifetimeFromTreeIfMissing(uint vesselPid, string recordingId, string context)
        {
            if (debrisTTLExpiry.ContainsKey(vesselPid) || tree?.Recordings == null)
                return;
            Recording rec;
            if (string.IsNullOrEmpty(recordingId)
                || !tree.Recordings.TryGetValue(recordingId, out rec)
                || rec == null
                || !rec.IsDebris)
                return;

            double expiryUT;
            string separationBpId, reason;
            if (!TryResolveDebrisExpiryUT(rec, tree, out expiryUT, out separationBpId, out reason))
            {
                ParsekLog.Verbose("BgRecorder",
                    $"Debris lifetime not re-armed: pid={vesselPid} rec={recordingId} " +
                    $"context={context} reason={reason}");
                return;
            }

            debrisTTLExpiry[vesselPid] = expiryUT;
            string line = $"Debris lifetime re-armed from the tree: pid={vesselPid} rec={recordingId} " +
                $"expiryUT={FormatDebrisUT(expiryUT)} separationBp={separationBpId} " +
                $"context={context}";
            // A recording with no trajectory yet is a debris piece being created right now
            // (a focused breakup child, a background debris parent continuation): its creator
            // sets the same deadline next, so this arm is not a hand-back worth an Info line.
            if (HasRecordedTrajectory(rec))
                ParsekLog.Info("BgRecorder", line);
            else
                ParsekLog.Verbose("BgRecorder", line + " (new recording)");
        }

        private static bool HasRecordedTrajectory(Recording rec)
            => (rec.Points != null && rec.Points.Count > 0)
                || (rec.TrackSections != null && rec.TrackSections.Count > 0)
                || (rec.OrbitSegments != null && rec.OrbitSegments.Count > 0);

        /// <summary>
        /// Ends a debris recording whose time limit ran out while the ACTIVE recorder held it:
        /// the flight host hands the piece back to the background first (so this recorder owns
        /// its tracking state), then this closes it exactly like a background time-limit end.
        /// False when the vessel is not a background member.
        /// </summary>
        internal bool EndDebrisRecordingForLifetime(uint vesselPid, double expiryUT, double endUT, string context)
        {
            if (tree?.BackgroundMap == null || !tree.BackgroundMap.ContainsKey(vesselPid))
            {
                ParsekLog.Warn("BgRecorder",
                    $"EndDebrisRecordingForLifetime: pid={vesselPid} is not a background member " +
                    $"context={context}");
                return false;
            }
            ParsekLog.Info("BgRecorder",
                $"Debris lifetime over for a piece handed back from the active recorder, ending recording: " +
                $"vesselPid={vesselPid} expiry={FormatDebrisUT(expiryUT)} " +
                $"currentUT={FormatDebrisUT(endUT)} context={context}");
            EndDebrisRecording(vesselPid, endUT, BackgroundRecordingEndReason.TtlExpired);
            return true;
        }

        /// <summary>
        /// Sets the debris TTL expiry for an externally-created debris recording.
        /// Called by ParsekFlight.ProcessBreakupEvent when adding debris child
        /// recordings to the active tree.
        /// </summary>
        public void SetDebrisExpiry(uint vesselPid, double expiryUT)
        {
            debrisTTLExpiry[vesselPid] = expiryUT;
            ParsekLog.Info("BgRecorder",
                "Debris expiry set: pid=" + vesselPid +
                ", expiryUT=" + expiryUT.ToString("F1", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Ends a debris recording: finalizes the recording with a terminal state,
        /// cleans up tracking state, removes from BackgroundMap.
        /// </summary>
        private void EndDebrisRecording(
            uint vesselPid,
            double endUT,
            BackgroundRecordingEndReason endReason)
        {
            debrisTTLExpiry.Remove(vesselPid);

            string recordingId;
            if (!tree.BackgroundMap.TryGetValue(vesselPid, out recordingId)) return;

            Recording rec = null;
            tree.Recordings.TryGetValue(recordingId, out rec);

            Vessel v = FlightRecorder.FindVesselByPid(vesselPid);
            if (v != null)
            {
                RefreshFinalizationCacheForVessel(
                    v,
                    recordingId,
                    v.loaded && !v.packed
                        ? FinalizationCacheOwner.BackgroundLoaded
                        : FinalizationCacheOwner.BackgroundOnRails,
                    "background_debris_end",
                    force: true);
            }
            else
            {
                RecordingFinalizationCache existingCache;
                BackgroundOnRailsState railsState;
                if ((!finalizationCaches.TryGetValue(vesselPid, out existingCache)
                        || !IsPotentiallyApplicableFinalizationCache(existingCache))
                    && onRailsStates.TryGetValue(vesselPid, out railsState))
                {
                    RefreshOnRailsFinalizationCache(
                        railsState,
                        endUT,
                        "background_debris_end_missing",
                        force: true);
                }
            }

            if (rec != null)
            {
                rec.ExplicitEndUT = endUT;
            }

            RecordingFinalizationCache cacheForApply = null;
            finalizationCaches.TryGetValue(vesselPid, out cacheForApply);

            // Close any burn still open on the debris (an SRB, a dropped stage at throttle):
            // every other recording end emits these, and the loaded state that tracks them is
            // dropped by OnVesselRemovedFromBackground below.
            EmitEndTerminalEvents(vesselPid, rec, endUT, "EndDebrisRecording");

            // Clean up tracking state — also flushes any accumulated TrackSections
            // to rec via OnVesselRemovedFromBackground → FlushTrackSectionsToRecording.
            OnVesselRemovedFromBackground(vesselPid, endUT);
            if (rec != null)
            {
                DebrisRelativeRecorderPolicy.NormalizeParentAnchoredRelativeRecording(
                    rec,
                    $"EndDebrisRecording pid={vesselPid}");
            }

            RecordingFinalizationCacheApplyResult cacheResult;
            bool cacheApplied = rec != null
                && TryApplyFinalizationCacheForBackgroundEnd(
                    rec,
                    cacheForApply,
                    vesselPid,
                    endUT,
                    "EndDebrisRecording",
                    allowStale: true,
                    requireDestroyedTerminal: false,
                    confirmedDestroyed: IsConfirmedDestroyedBackgroundEnd(endReason),
                    out cacheResult);

            if (rec != null && !cacheApplied && !rec.TerminalStateValue.HasValue)
            {
                if (v == null)
                {
                    rec.StampTerminalState(TerminalState.Destroyed, "EndDebrisRecording.vesselGone");
                }
                else
                {
                    rec.StampTerminalState(
                        RecordingTree.DetermineTerminalState((int)v.situation, v),
                        "EndDebrisRecording.situation");
                    ParsekFlight.CaptureTerminalOrbit(rec, v);
                }
            }

            tree.BackgroundMap.Remove(vesselPid);

            // Bug #280 follow-up (PR #177): persist the flushed data + snapshot to
            // disk IMMEDIATELY at finalization. The #280 fix (PR #167) wired
            // PersistFinalizedRecording into OnBackgroundVesselWillDestroy and
            // Shutdown but left EndDebrisRecording — the CheckDebrisTTL termination
            // site for both the v == null "destroyed/despawned" branch and the 60s
            // TTL expiry branch — uncovered. PR #176's #278 fix removed the
            // user-visible symptom by stopping the blanket-Destroyed stamp in
            // FinalizePendingLimboTreeForRevert, but the underlying #280 wiring
            // gap remains and would re-surface as data loss the moment a future
            // change reintroduces a code path that depends on the TTL/destroyed
            // sub-path persisting at finalization. Mirroring the call here closes
            // the gap so the TTL path matches the destroy/shutdown paths.
            if (rec != null)
            {
                PersistFinalizedRecording(rec, $"EndDebrisRecording pid={vesselPid}");
            }

            ParsekLog.Info("BgRecorder",
                $"Debris recording ended: vesselPid={vesselPid} recId={recordingId} " +
                $"terminal={rec?.TerminalStateValue?.ToString() ?? "null"}");
        }

        /// <summary>
        /// Emits the terminal EngineShutdown / RCSStopped / RoboticMotionStopped events a loaded
        /// vessel owes its recording when <see cref="EndDebrisRecording"/> or
        /// <see cref="EndTerminatedMember"/> (<paramref name="context"/>) closes it, at the end UT. A recording already sealed as destroyed is left alone (its terminal payload is
        /// sealed, as <see cref="FinalizeAllForCommit"/> does), and an on-rails debris has no
        /// tracking state (its rails transition already emitted them).
        /// </summary>
        private void EmitEndTerminalEvents(uint vesselPid, Recording rec, double endUT, string context)
        {
            BackgroundVesselState loadedState;
            if (rec == null || !loadedStates.TryGetValue(vesselPid, out loadedState))
            {
                ParsekLog.Verbose("BgRecorder",
                    $"{context}: terminal events skipped pid={vesselPid} " +
                    $"reason={(rec == null ? "no-recording" : "no-loaded-state")}");
                return;
            }
            if (rec.VesselDestroyed)
            {
                ParsekLog.Verbose("BgRecorder",
                    $"{context}: terminal events skipped pid={vesselPid} " +
                    $"rec={rec.RecordingId} reason=destroyed-sealed");
                return;
            }

            FinishPartStateFlicker(loadedState, rec);
            FinishDrainValves(loadedState, rec, endUT);
            var terminalEvents = FlightRecorder.EmitTerminalEngineAndRcsEvents(
                loadedState.activeEngineKeys, loadedState.activeRcsKeys, loadedState.activeRoboticKeys,
                loadedState.lastRoboticPosition, endUT, "BgRecorder");
            if (terminalEvents.Count > 0)
            {
                rec.PartEvents.AddRange(terminalEvents);
                rec.MarkFilesDirty();
            }
            ParsekLog.Verbose("BgRecorder",
                $"{context}: emitted {terminalEvents.Count} terminal event(s) pid={vesselPid} " +
                $"rec={rec.RecordingId} UT={endUT.ToString("F2", CultureInfo.InvariantCulture)}");
        }

        /// <summary>
        /// Phase 7 (review pass 3): pure gate predicate for the background
        /// surface-clearance computation. Mirrors the foreground gate in
        /// <see cref="FlightRecorder.ShouldEmitSurfaceClearance"/> so xUnit can
        /// pin the four-condition AND without needing a live <c>Vessel</c> /
        /// <c>FlightGlobals</c> runtime. The Unity-only
        /// <c>TerrainAltitude</c> call is isolated in
        /// <see cref="ApplySurfaceClearanceToPoint"/>.
        ///
        /// <para>All four conditions must hold for the BG sampler to
        /// populate <c>recordedGroundClearance</c>: a section must be
        /// active (no orphaned samples), the section must be
        /// <see cref="ReferenceFrame.Absolute"/> (RELATIVE sections store
        /// metres in lat/lon/alt — terrain math would be nonsense), the
        /// environment must be a surface-clearance environment, and the body
        /// must have a PQS controller (gas giants without surface mesh return
        /// zero from <c>TerrainAltitude</c>, which would produce a wrong-sign
        /// clearance).</para>
        /// </summary>
        internal static bool ShouldEmitBackgroundSurfaceClearance(
            bool trackSectionActive,
            ReferenceFrame frame,
            SegmentEnvironment env,
            bool hasPqsController)
        {
            return FlightRecorder.ShouldEmitSurfaceClearance(
                trackSectionActive, frame, env, hasPqsController);
        }

        /// <summary>
        /// Pure gate predicate for the body-fixed-shadow clearance path.
        /// Mirrors
        /// <see cref="ShouldEmitBackgroundSurfaceClearance"/> but forces
        /// <see cref="ReferenceFrame.Absolute"/> -- the shadow carries
        /// genuine body-fixed lat/lon/alt regardless of the active
        /// section's frame. The remaining three conditions
        /// (<c>trackSectionActive</c>, surface env, PQS) still apply.
        /// </summary>
        internal static bool ShouldEmitBackgroundBodyFixedShadowClearance(
            bool trackSectionActive,
            SegmentEnvironment env,
            bool hasPqsController)
        {
            return FlightRecorder.ShouldEmitSurfaceClearance(
                trackSectionActive,
                ReferenceFrame.Absolute,
                env,
                hasPqsController);
        }

        /// <summary>
        /// Apply v9 surface clearance to the body-fixed shadow
        /// copy that gets stored in <c>TrackSection.bodyFixedFrames</c>
        /// alongside a RELATIVE section. The in-frames <c>point</c> stays
        /// NaN-clearance because anchor-local metre offsets in
        /// <c>lat/lon/alt</c> are not body-fixed coordinates -- but the shadow
        /// carries genuine body-fixed lat/lon/alt and the body-fixed
        /// primary playback path applies terrain correction via
        /// <c>recordedGroundClearance</c>. Without this helper, parent-
        /// anchored surface debris recorded inside a parent-relative section
        /// would replay at raw recorded altitude and bury or pop on terrain
        /// differences.
        ///
        /// <para>Per-section stats (<c>surfaceMobileMin/MaxClearanceThisSection</c>,
        /// etc.) are intentionally NOT updated here: those track the
        /// section's own primary <c>frames</c> samples, not the parallel
        /// body-fixed shadow store.</para>
        /// </summary>
        private static void ApplySurfaceClearanceToBodyFixedShadow(
            BackgroundVesselState state,
            Vessel bgVessel,
            ref TrajectoryPoint shadow)
        {
            bool hasPqs = bgVessel != null && bgVessel.mainBody != null
                && bgVessel.mainBody.pqsController != null;
            if (!ShouldEmitBackgroundBodyFixedShadowClearance(
                    state != null && state.trackSectionActive,
                    state != null && state.trackSectionActive
                        ? state.currentTrackSection.environment
                        : SegmentEnvironment.SurfaceMobile,
                    hasPqs))
            {
                return;
            }
            double terrainHeight = bgVessel.mainBody.TerrainAltitude(
                shadow.latitude, shadow.longitude, true);
            shadow.recordedGroundClearance = shadow.altitude - terrainHeight;
        }

        private static void ApplySurfaceClearanceToPoint(
            BackgroundVesselState state,
            Vessel bgVessel,
            ref TrajectoryPoint point)
        {
            bool hasPqs = bgVessel != null && bgVessel.mainBody != null && bgVessel.mainBody.pqsController != null;
            if (!ShouldEmitBackgroundSurfaceClearance(
                    state != null && state.trackSectionActive,
                    state != null && state.trackSectionActive
                        ? state.currentTrackSection.referenceFrame
                        : ReferenceFrame.Absolute,
                    state != null && state.trackSectionActive
                        ? state.currentTrackSection.environment
                        : SegmentEnvironment.SurfaceMobile,
                    hasPqs))
            {
                return;
            }

            double terrainHeight = bgVessel.mainBody.TerrainAltitude(point.latitude, point.longitude, true);
            point.recordedGroundClearance = point.altitude - terrainHeight;
            state.surfaceMobileSamplesThisSection++;
            if (double.IsNaN(state.surfaceMobileMinClearanceThisSection)
                || point.recordedGroundClearance < state.surfaceMobileMinClearanceThisSection)
                state.surfaceMobileMinClearanceThisSection = point.recordedGroundClearance;
            if (double.IsNaN(state.surfaceMobileMaxClearanceThisSection)
                || point.recordedGroundClearance > state.surfaceMobileMaxClearanceThisSection)
                state.surfaceMobileMaxClearanceThisSection = point.recordedGroundClearance;
            state.surfaceMobileClearanceSumThisSection += point.recordedGroundClearance;
        }

        /// <summary>
        /// Pure decision: should a background vessel split be skipped because
        /// the parent recording's generation already meets the cascade-depth cap?
        /// True means HandleBackgroundVesselSplit returns without creating any
        /// branch, child recordings, or parent continuation; the parent's
        /// existing recording continues sampling unchanged. The cap applies to plain
        /// debris only: a controllable parent (crew or a probe core, see
        /// <see cref="IsCascadeCapControllableParent"/>) records every breakup
        /// (owner ruling Q14, 2026-11-18).
        /// </summary>
        internal static bool ShouldSkipForCascadeCap(int parentGeneration, bool parentControllable)
            => !parentControllable && parentGeneration >= MaxRecordingGeneration;

        /// <summary>
        /// Pure: is the parent of a background split exempt from the cascade cap? A recording
        /// that is not debris was created for a vessel with crew or a command module (a
        /// separated child that <c>ParsekFlight.ShouldRecordAsOwnBranch</c> accepted, an EVA
        /// kerbal, a launched vessel), and keeps the exemption when the breakup took its
        /// controller away; a debris recording whose live vessel now records as its own branch
        /// (crew boarded it) is exempt too.
        /// </summary>
        internal static bool IsCascadeCapControllableParent(
            bool parentRecordingIsDebris, bool liveParentRecordsAsOwnBranch)
            => !parentRecordingIsDebris || liveParentRecordsAsOwnBranch;

        #endregion
    }
}
