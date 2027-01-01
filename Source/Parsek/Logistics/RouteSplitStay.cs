using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// A docked stay recorded as several legs. An EVA, a boarding or another ship's undock ends
    /// the recording that carries the dock's connection window and starts a new one, so the undock
    /// that ends the stay closes a later leg. This type finds the stay's legs back from that undock
    /// and completes the window on the leg that carries it. Pure over the tree.
    ///
    /// <para>The legs are told by the branch points, never by vessel pid or guid: the merged vessel
    /// may change both at a split. The way back ends at the first Dock merge, because the pair that
    /// parts belongs to the newest dock. Past a later dock the cargo of the two sides is no longer
    /// the dock's own exchange (a payload the ship carried on to a station, a third ship that
    /// brought or took cargo), so such an older window stays open and the route analysis refuses
    /// the flight.</para>
    ///
    /// <para>A committed recording is never written. When the dock's recording was saved while the
    /// pair was docked, the completed window is a COPY (same <see cref="RouteConnectionWindow.WindowId"/>)
    /// on the recording the undock ended, and the saved one stays open. The same pair of windows
    /// comes from a return that records on into the saved recording: the commit keeps the saved row
    /// and appends the rest as its next chain piece, which takes the closed window. Every reader
    /// that asks whether or when a dock ended goes through <see cref="RouteWindowPairs.WindowsOf"/>, which reads the
    /// two as one window on the dock's own recording.</para>
    /// </summary>
    internal static partial class RouteSplitStay
    {
        private const string Tag = "Flight";

        /// <summary>A window's undock time and its branch point's are one value; the slack covers a
        /// text round trip.</summary>
        private const double SameInstantSeconds = 1e-3;

        /// <summary>
        /// Completes the connection window the undock of <paramref name="undocked"/> (the recording
        /// it ends) closes: the recording's own open window as always, else the open window on the
        /// earlier leg of the same docked stay. An undock that does not part the window's two sides
        /// leaves it open. An earlier leg that is committed (<paramref name="isCommitted"/>) is never
        /// written: the completed window goes as a copy onto <paramref name="undocked"/>, which the
        /// flight under way made. Parts that left the pair during the stay
        /// count with what they held when they left; when that was not recorded and they could hold
        /// cargo the window stays open. So it does when that earlier visit was saved and the cargo may
        /// not be the two ships' own exchange (<see cref="FindUnrecordedExchange"/>). Returns the
        /// recording that holds the completed window, else null.
        /// </summary>
        internal static Recording TryCompleteWindowAtUndock(
            RecordingTree tree, Recording undocked, double undockUT,
            Func<string, bool> isCommitted, params ConfigNode[] undockSnapshots)
        {
            if (undocked == null)
                return null;
            if (FindOpenWindow(undocked.RouteConnectionWindows) != null)
                return RouteProofCapture.TryCompleteLatestRouteConnectionWindow(undocked, undockUT, undockSnapshots)
                    ? undocked : null;

            List<Recording> legs = CollectLegsBack(tree, undocked, out string end);
            HashSet<string> legIds = IdsOf(legs);
            Recording carrier = null;
            RouteConnectionWindow window = null;
            for (int i = 1; i < legs.Count && window == null; i++)
            {
                carrier = legs[i];
                window = FindOpenWindow(RouteWindowPairs.WindowsOf(tree.Recordings, carrier, legIds));
            }
            if (window == null)
            {
                ParsekLog.Verbose(Tag,
                    $"Route window undock completion skipped: no open window recording={undocked.RecordingId ?? "<none>"} " +
                    $"legsBack={legs.Count - 1} end={end}");
                return null;
            }

            string where = $"window={window.WindowId ?? "<none>"} carrier={carrier.RecordingId ?? "<none>"} " +
                $"undocked={undocked.RecordingId ?? "<none>"} ut={undockUT.ToString("R", CultureInfo.InvariantCulture)}";
            if (!RouteProofCapture.TryVerifyRoutePartSetsSeparated(undockSnapshots,
                    window.TransportPartPersistentIds, window.EndpointPartPersistentIds,
                    out _, out _, out _))
            {
                ParsekLog.Verbose(Tag, $"Route window of a split stay stays open: undock does not part its two sides {where}");
                return null;
            }
            if (!TryCollectDepartedParts(tree, legs, carrier, window, undockSnapshots,
                    out HashSet<uint> missing, out ConfigNode[] departed, out uint unknownPart))
            {
                ParsekLog.Info(Tag,
                    $"Route window of a split stay stays open: a part that could hold cargo left unrecorded {where} " +
                    $"part={unknownPart.ToString(CultureInfo.InvariantCulture)}");
                return null;
            }
            // The stay ended for the endpoint when its own body left: what is let go here is a piece
            // the ship took off it, and cargo in that piece never reached the endpoint.
            if (missing.Overlaps(window.EndpointPartPersistentIds)
                && !HoldsPart(undockSnapshots, window.EndpointRootPartUId))
            {
                ParsekLog.Info(Tag,
                    $"Route window of a split stay stays open: the other vessel's root part is in neither half {where} " +
                    $"root={window.EndpointRootPartUId.ToString(CultureInfo.InvariantCulture)}");
                return null;
            }
            bool carrierCommitted = isCommitted != null && isCommitted(carrier.RecordingId);
            RouteConnectionWindow completed = carrierCommitted ? window.DeepClone() : window;
            if (!RouteProofCapture.CompleteRouteConnectionWindow(completed, undockUT, undockSnapshots, departed, missing))
                return null;
            Recording holder = carrier;
            if (carrierCommitted)
            {
                string unrecorded = FindUnrecordedExchange(tree, legs, window, completed, missing.Count > 0);
                if (unrecorded != null)
                {
                    ParsekLog.Info(Tag, $"Route window of a split stay stays open: {unrecorded} {where}");
                    return null;
                }
                holder = undocked;
                if (undocked.RouteConnectionWindows == null)
                    undocked.RouteConnectionWindows = new List<RouteConnectionWindow>();
                undocked.RouteConnectionWindows.Add(completed);
            }
            holder.MarkFilesDirty();
            ParsekLog.Info(Tag,
                $"Route window of a split stay completed: {where} legs={legs.IndexOf(carrier) + 1} " +
                $"partsLeftDuringStay={missing.Count} departures={departed.Length} " +
                $"writtenOn={holder.RecordingId ?? "<none>"} carrierCommitted={(carrierCommitted ? "1" : "0")}");
            return holder;
        }

        private static HashSet<string> IdsOf(List<Recording> legs)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (Recording leg in legs)
                ids.Add(leg.RecordingId ?? "");
            return ids;
        }

        /// <summary>
        /// The start-docked origin BIND (P12) at the undock that ends <paramref name="undocked"/>:
        /// reduces the two post-split snapshots to part-pid sets and hands the decision to
        /// <see cref="RouteProofCapture.TryBindStartDockedOriginAtUndock"/>, which owns the binding
        /// rule, the guid gate, the manifest re-scoping and the pickup validation.
        ///
        /// <para>The FIRST side is the half that keeps the recorded vessel (the focused vessel, or
        /// the vessel nobody flies whose recording goes on). It is only a proxy for "which half the
        /// run is flying" and it is wrong whenever the merge made the PARTNER dominant (a rover
        /// that took fuel off another while KSP kept the other's vessel), so
        /// <see cref="RouteProofCapture.ResolveTransportHalfAtUndock"/> picks the transport from
        /// the run's ACTIONS with that side as the last resort.</para>
        ///
        /// <para>A stay of several recordings with no recorded dock is measured from the first of
        /// them (<see cref="FindPairAtStartOfStay"/>).</para>
        /// </summary>
        internal static bool TryBindStartDockedOrigin(
            RecordingTree tree, Recording undocked, double undockUT,
            uint firstLivePid, string firstLiveGuid, ConfigNode firstSnapshot,
            uint otherLivePid, string otherLiveGuid, ConfigNode otherSnapshot,
            string logTag, Func<string, bool> isCommitted = null)
        {
            RouteOriginProof proof = undocked?.RouteOriginProof;
            if (proof == null)
                return false;

            List<uint> firstPids = VesselSnapshotOps.CollectPartPersistentIds(firstSnapshot);
            List<uint> otherPids = VesselSnapshotOps.CollectPartPersistentIds(otherSnapshot);

            // THE PREVIOUS RECORDING OF THIS VESSEL
            // (ROUTE-ORIGIN-PROOF-PICKUP-PREDATING-THE-RECORDING). This recording opened
            // already docked, so it cannot have witnessed the load that put the cargo aboard
            // - but the recording BEFORE it can, and its connection windows are persisted.
            // The traversal is live because only here are the tree and its branch points in
            // hand; the DECISION is the pure ClassifyPredecessorPickup, which sees only the
            // window list. The walk is guid-gated and never leaves the tree; see
            // docs/dev/research/pickup-predating-the-recording.md.
            bool havePredecessor = RouteProofCapture.TryResolveOriginProofPredecessor(
                tree, undocked, out Recording predecessorRec, out string predecessorReason);
            ParsekLog.Verbose(logTag,
                $"RouteOriginProof predecessor walk: recording={undocked.RecordingId ?? "<none>"} " +
                $"resolved={(havePredecessor ? "1" : "0")} reason={predecessorReason} " +
                $"predecessor={(havePredecessor ? predecessorRec.RecordingId : "<none>")} " +
                $"predecessorWindows={(havePredecessor ? (predecessorRec.RouteConnectionWindows?.Count ?? 0) : 0)}");

            List<RouteConnectionWindow> stayWindows =
                WindowsOfStay(tree, undocked, undockUT, out Recording windowCarrier);
            // Without a dock's window the pair the stay's first recording found is the witness: a
            // later one opens with what was loaded before it already aboard. Bound on a copy, because
            // the cargo may turn out not to be the two ships' own.
            List<Recording> stay = null;
            StartDockedSeamPair first = stayWindows == null ? FindPairAtStartOfStay(tree, undocked, out stay) : null;
            if (first != null)
            {
                proof = proof.DeepClone();
                proof.StartDockedPair = first.DeepClone();
            }
            bool bound = RouteProofCapture.TryBindStartDockedOriginAtUndock(
                proof,
                firstPids,
                otherPids,
                firstSnapshot,
                undocked.VesselSnapshot,
                otherLivePid,
                otherLiveGuid,
                undocked.VesselPersistentId,
                undocked.RecordedVesselGuid,
                undockUT,
                undocked.RecordingId,
                backgroundSideSnapshot: otherSnapshot,
                recordingConnectionWindows: stayWindows,
                activeSideLiveVesselPid: firstLivePid,
                activeSideLiveVesselGuid: firstLiveGuid,
                predecessorConnectionWindows: havePredecessor ? predecessorRec.RouteConnectionWindows : null,
                recordingStartUT: undocked.StartUT,
                predecessorContext: havePredecessor ? predecessorRec.RecordingId : null,
                stayWindowRecordingId: windowCarrier != null && windowCarrier != undocked
                    ? windowCarrier.RecordingId : null);

            if (bound && first != null)
                bound = AcceptWholeStay(tree, undocked, stay, first, proof, undockUT,
                    isCommitted ?? RecordingStore.IsCommittedRecordingId, logTag, firstSnapshot, otherSnapshot);
            if (bound)
                undocked.MarkFilesDirty();

            ParsekLog.Verbose(logTag,
                $"RouteOriginProof bind attempt: parent={undocked.RecordingId ?? "<none>"} " +
                $"bound={(bound ? "1" : "0")} bindState={proof.StartDockedOriginBindState} " +
                $"activePid={firstLivePid.ToString(CultureInfo.InvariantCulture)} " +
                $"backgroundPid={otherLivePid.ToString(CultureInfo.InvariantCulture)} " +
                $"activeParts={firstPids?.Count ?? 0} backgroundParts={otherPids?.Count ?? 0}");
            return bound;
        }

        /// <summary>
        /// The windows that witnessed the dock of the pair the undock of <paramref name="undocked"/>
        /// parts: the recording's own, else the ones of the nearest earlier leg of the stay that were
        /// open until this undock. Null when none. The start-docked origin bind reads them, because
        /// a leg after a split opens already docked and would read a delivery as an unknown pickup.
        /// <paramref name="carrier"/> is the recording that holds them.
        /// </summary>
        internal static List<RouteConnectionWindow> WindowsOfStay(
            RecordingTree tree, Recording undocked, double undockUT, out Recording carrier)
        {
            List<Recording> legs = CollectLegsBack(tree, undocked, out _);
            HashSet<string> legIds = IdsOf(legs);
            carrier = undocked;
            List<RouteConnectionWindow> own = RouteWindowPairs.WindowsOf(tree?.Recordings, undocked, legIds);
            if (own.Count > 0)
                return own;
            for (int i = 1; i < legs.Count; i++)
            {
                List<RouteConnectionWindow> open = RouteWindowPairs.WindowsOf(tree.Recordings, legs[i], legIds).FindAll(
                    w => w != null && (!w.IsComplete || Math.Abs(w.UndockUT - undockUT) <= SameInstantSeconds));
                if (open.Count > 0)
                {
                    carrier = legs[i];
                    return open;
                }
            }
            carrier = null;
            return null;
        }

        // The newest window that has no undock yet.
        private static RouteConnectionWindow FindOpenWindow(List<RouteConnectionWindow> windows)
        {
            for (int i = (windows?.Count ?? 0) - 1; i >= 0; i--)
            {
                if (windows[i] != null && !windows[i].IsComplete)
                    return windows[i];
            }
            return null;
        }

        /// <summary>
        /// The recordings of one vessel back from <paramref name="last"/> (first in the list) to the
        /// one a Dock started, or to the first whose predecessor cannot be told. At a merge that is
        /// no dock (a boarding) the way back is the one parent that is not a kerbal on EVA.
        /// <paramref name="end"/> names why it stopped.
        /// </summary>
        internal static List<Recording> CollectLegsBack(RecordingTree tree, Recording last, out string end)
        {
            var legs = new List<Recording>();
            end = "no-tree";
            if (tree?.Recordings == null || last == null)
                return legs;
            var seen = new HashSet<Recording>();
            Recording current = last;
            while (true)
            {
                if (!seen.Add(current))
                {
                    end = "cycle";
                    return legs;
                }
                legs.Add(current);
                Recording previous;
                if (string.IsNullOrEmpty(current.ParentBranchPointId))
                {
                    previous = RouteHarvestAnalysis.FindChainPredecessor(tree, current);
                    end = "first-leg";
                }
                else
                {
                    BranchPoint bp = tree.BranchPoints?.Find(
                        b => b != null && string.Equals(b.Id, current.ParentBranchPointId, StringComparison.Ordinal));
                    if (bp != null && bp.Type == BranchPointType.Dock)
                    {
                        end = "dock";
                        return legs;
                    }
                    previous = SingleShipParent(tree, bp);
                    end = "parent-unknown";
                }
                if (previous == null)
                    return legs;
                current = previous;
            }
        }

        private static Recording SingleShipParent(RecordingTree tree, BranchPoint bp)
        {
            Recording found = null;
            for (int i = 0; bp?.ParentRecordingIds != null && i < bp.ParentRecordingIds.Count; i++)
            {
                string id = bp.ParentRecordingIds[i];
                if (string.IsNullOrEmpty(id) || !tree.Recordings.TryGetValue(id, out Recording parent)
                    || parent == null || !string.IsNullOrEmpty(parent.EvaCrewName))
                    continue;
                if (found != null)
                    return null;
                found = parent;
            }
            return found;
        }

        // The parts of the window's two sides that are in neither half of the undock (another ship
        // that was docked there left, a tank was dropped), each as it was when it left. False when
        // one of them could hold cargo and no recording of the tree holds it as it left.
        private static bool TryCollectDepartedParts(
            RecordingTree tree, List<Recording> legs, Recording carrier, RouteConnectionWindow window,
            ConfigNode[] undockSnapshots, out HashSet<uint> missing, out ConfigNode[] departed, out uint unknownPart)
        {
            unknownPart = 0u;
            missing = new HashSet<uint>(window.TransportPartPersistentIds);
            missing.UnionWith(window.EndpointPartPersistentIds);
            for (int i = 0; i < undockSnapshots.Length; i++)
                missing.ExceptWith(VesselSnapshotOps.CollectPartPersistentIds(undockSnapshots[i]) ?? new List<uint>());
            departed = Array.Empty<ConfigNode>();
            if (missing.Count == 0)
                return true;

            HashSet<string> legIds = IdsOf(legs);
            var splits = tree.BranchPoints.FindAll(bp => bp?.ParentRecordingIds != null
                && bp.ChildRecordingIds != null && bp.UT >= window.DockUT && legIds.Overlaps(bp.ParentRecordingIds));
            splits.Sort((a, b) => b.UT.CompareTo(a.UT));

            var left = new HashSet<uint>(missing);
            var found = new List<ConfigNode>();
            foreach (BranchPoint bp in splits)
            {
                foreach (string childId in bp.ChildRecordingIds)
                {
                    if (left.Count == 0 || string.IsNullOrEmpty(childId) || legIds.Contains(childId)
                        || !tree.Recordings.TryGetValue(childId, out Recording child))
                        continue;
                    ConfigNode parts = TakeParts(child?.GhostVisualSnapshot, left);
                    if (parts != null)
                        found.Add(parts);
                }
            }
            departed = found.ToArray();
            foreach (uint pid in left)
            {
                if (!CouldHoldCargo(carrier.GhostVisualSnapshot, pid))
                    continue;
                unknownPart = pid;
                return false;
            }
            return true;
        }

        // False too when the part's launch-unique id (its flightID) was not read at the dock.
        private static bool HoldsPart(ConfigNode[] snapshots, uint flightId)
        {
            if (flightId == 0u)
                return false;
            string uid = flightId.ToString(CultureInfo.InvariantCulture);
            foreach (ConfigNode snapshot in snapshots)
            {
                foreach (ConfigNode part in snapshot?.GetNodes("PART") ?? Array.Empty<ConfigNode>())
                {
                    if (string.Equals(part.GetValue("uid"), uid, StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }

        // The parts of the snapshot that are in wanted, taken out of wanted; null when none.
        private static ConfigNode TakeParts(ConfigNode snapshot, HashSet<uint> wanted)
        {
            if (snapshot == null)
                return null;
            ConfigNode taken = null;
            foreach (ConfigNode part in snapshot.GetNodes("PART"))
            {
                if (!VesselSnapshotOps.TryGetPartPersistentId(part, out uint pid) || !wanted.Remove(pid))
                    continue;
                if (taken == null)
                    taken = new ConfigNode("VESSEL");
                taken.AddNode(part);
            }
            return taken;
        }

        // Read from the docked pair as it was at the dock; a pair or a part it does not hold is
        // told as one that could.
        private static bool CouldHoldCargo(ConfigNode dockedPair, uint pid)
        {
            var one = new HashSet<uint> { pid };
            List<uint> parts = VesselSnapshotOps.CollectPartPersistentIds(dockedPair);
            if (parts == null || !parts.Contains(pid))
                return true;
            return RouteHarvestAnalysis.HasResourceStorage(VesselSnapshotOps.ExtractResourceManifest(dockedPair, one))
                || (VesselSnapshotOps.ExtractInventoryPayloadItems(dockedPair, one)?.Count ?? 0) > 0;
        }

        /// <summary>
        /// True when <paramref name="window"/>, carried by <paramref name="carrier"/>, was closed by
        /// an undock of the flight whose recordings are <paramref name="path"/>. A window whose
        /// undock lies past its recording's end was closed on a later leg; when that leg is not on
        /// the path (a Re-Fly from the middle of the stay replaced it) the undock never happened in
        /// this flight and the window reads as open. True when the tree holds no undock at that time
        /// to tell by. Pure.
        /// </summary>
        internal static bool IsClosedOnPath(
            RecordingTree tree, ICollection<string> path, Recording carrier, RouteConnectionWindow window)
        {
            if (window == null || !window.IsComplete)
                return false;
            if (tree?.BranchPoints == null || path == null || carrier == null
                || carrier.EndUT >= window.UndockUT - SameInstantSeconds)
                return true;
            bool sawUndock = false;
            foreach (BranchPoint bp in tree.BranchPoints)
            {
                if (!IsUndockAt(bp, window.UndockUT))
                    continue;
                sawUndock = true;
                foreach (string parentId in bp.ParentRecordingIds)
                {
                    if (parentId != null && path.Contains(parentId))
                        return true;
                }
            }
            return !sawUndock;
        }

        /// <summary>
        /// The legs of the docked stay the window of <paramref name="dockUT"/> records, in time
        /// order, with the undock that ended it; null when the stay was not split
        /// (<paramref name="docked"/>, the dock's own recordings, reach that undock), when it has no
        /// recorded undock, or when the legs cannot be followed back to <paramref name="docked"/>.
        /// <paramref name="line"/> (null: every recording) holds the legs a completed copy of the
        /// window counts on (<see cref="RouteWindowPairs.WindowsOf"/>). Pure.
        /// </summary>
        internal static List<Recording> FindSplitStayLegs(
            RecordingTree tree, List<Recording> docked, double dockUT, out BranchPoint undock,
            ICollection<string> line = null)
        {
            undock = null;
            if (tree?.BranchPoints == null || docked == null)
                return null;
            foreach (Recording rec in docked)
            {
                RouteConnectionWindow window = RouteWindowPairs.WindowsOf(tree.Recordings, rec, line).Find(
                    w => w != null && w.IsComplete && Math.Abs(w.DockUT - dockUT) <= SameInstantSeconds);
                if (window == null)
                    continue;
                foreach (BranchPoint bp in tree.BranchPoints)
                {
                    if (!IsUndockAt(bp, window.UndockUT))
                        continue;
                    foreach (string parentId in bp.ParentRecordingIds)
                    {
                        if (string.IsNullOrEmpty(parentId)
                            || !tree.Recordings.TryGetValue(parentId, out Recording parent)
                            || docked.Contains(parent))
                            continue;
                        List<Recording> legs = CollectLegsBack(tree, parent, out _);
                        if (!legs.Contains(rec))
                            continue;
                        legs.Reverse();
                        undock = bp;
                        return legs;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// The recording the undock that closed <paramref name="window"/> ended:
        /// <paramref name="holder"/>, or the later leg of its docked stay that undocked. Null when the
        /// tree holds undocks at that time and none of them parts this stay. Pure.
        /// </summary>
        internal static Recording FindUndockedLeg(RecordingTree tree, Recording holder, RouteConnectionWindow window)
        {
            if (tree?.BranchPoints == null || holder.EndUT >= window.UndockUT - SameInstantSeconds)
                return holder;
            bool sawUndock = false;
            foreach (BranchPoint bp in tree.BranchPoints)
            {
                if (!IsUndockAt(bp, window.UndockUT))
                    continue;
                sawUndock = true;
                foreach (string parentId in bp.ParentRecordingIds)
                {
                    if (!string.IsNullOrEmpty(parentId)
                        && tree.Recordings.TryGetValue(parentId, out Recording parent)
                        && CollectLegsBack(tree, parent, out _).Contains(holder))
                        return parent;
                }
            }
            return sawUndock ? null : holder;
        }

        private static bool IsUndockAt(BranchPoint bp, double ut)
            => bp != null && bp.Type == BranchPointType.Undock && bp.ParentRecordingIds != null
                && Math.Abs(bp.UT - ut) <= SameInstantSeconds;
    }
}
