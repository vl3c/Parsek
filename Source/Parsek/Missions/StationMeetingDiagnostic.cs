using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek
{
    // Step 1 of the looped station dock (todo LOOPED-DOCK-LIVE-STATION, lane LSD-0): a READ-ONLY
    // measurement. When a mission loop unit is built for a mission that meets a vessel outside the
    // mission (a Dock branch point whose partner no recording of the tree claims, or a Relative
    // section behind an emitted VesselOrbital constraint), one Verbose line reports the recorded
    // meeting point, the live station's pass time, miss distance, the orbit-scaled move limit, the
    // classification and bias, whether today's schedule emitted a station constraint, and the phase
    // residual the present first launch carries with and without the live bias. Nothing here feeds
    // back into the unit: the builder's output is byte-identical with or without this line.

    /// <summary>Where the station of a looped mission was found.</summary>
    internal enum StationMeetingOrigin
    {
        RelativeSection,
        DockBranchPoint,
        /// <summary>The undock that starts a supply route at its origin station
        /// (<see cref="StationOriginLock"/>): read like a dock, the position from the recording
        /// covering the undock, the velocity from the station's own recording after it.</summary>
        OriginUndock
    }

    /// <summary>The foreign station a looped mission meets, and the recorded data to read the
    /// meeting point from.</summary>
    internal struct StationMeetingCandidate
    {
        public StationMeetingOrigin Origin;
        public uint StationPid;
        /// <summary>The station's launch guid when the recording knows it, else null (pid-only).</summary>
        public string StationGuid;
        /// <summary>The recording carrying the section or docking at the branch point.</summary>
        public Recording Carrier;
        public TrackSection Section;
        public bool OwnerIsStation;
        /// <summary>Relative: the first UT inside the member window. Dock: the dock UT.</summary>
        public double UT;
        public string BranchPointId;
        /// <summary>Foreign Dock branch points inside the included windows (evidence count).</summary>
        public int ForeignDockCount;
        /// <summary>Dock: the branch point's merged child (the docked stack), whose first
        /// coasting samples after the dock give the station's velocity; null when the tree has
        /// none.</summary>
        public Recording DockedStack;
        /// <summary>Dock: a committed recording of the station itself from another tree that
        /// covers the dock UT (its pid, a launch guid that does not conclusively differ, not
        /// debris), the second source of the station's velocity; null when none.</summary>
        public Recording StationRecording;
    }

    internal static class StationMeetingDiagnostic
    {
        internal const string Tag = "MissionPeriodicity";

        private const double WindowEpsilonSeconds = 1e-3;

        /// <summary>
        /// Finds the foreign station the included members meet. A Relative section behind the
        /// emitted VesselOrbital constraint (<paramref name="emittedStationPid"/> != 0) wins, the
        /// earliest one; otherwise the earliest Dock branch point inside a member window whose
        /// single parent is a member, whose target pid is set, is not the docking vessel itself,
        /// and is claimed by no recording of the tree
        /// (<see cref="MissionCrossTreeDock.FindSameTreeDockClaims"/>, the walker's rule). Pure.
        /// </summary>
        internal static bool TryFindStation(
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed,
            uint emittedStationPid,
            out StationMeetingCandidate candidate)
        {
            candidate = default;
            if (tree == null || memberWindows == null || committed == null)
                return false;

            bool haveRelative = emittedStationPid != 0
                && TryFindRelativeSection(memberWindows, committed, emittedStationPid, out candidate);

            StationMeetingCandidate dock;
            int foreignDocks = CollectForeignDocks(tree, memberWindows, committed, out dock);
            if (haveRelative)
            {
                candidate.ForeignDockCount = foreignDocks;
                return true;
            }
            if (foreignDocks == 0)
                return false;
            candidate = dock;
            candidate.ForeignDockCount = foreignDocks;
            return true;
        }

        /// <summary>How far (s) a tree's Dock branch point may sit from a supply route's recorded
        /// destination dock UT and still be that dock (the origin undock's tolerance,
        /// <see cref="StationOriginLock.UndockMatchSeconds"/>).</summary>
        internal const double DestinationDockMatchSeconds = StationOriginLock.UndockMatchSeconds;

        /// <summary>
        /// The route-focus station search (todo ROUTES-FINISH-1-0-6 C3, plan 4.3): the
        /// destination's Dock branch point nearest <see cref="StationLockFocus.DockUT"/> within
        /// <see cref="DestinationDockMatchSeconds"/> among ALL the tree's Dock branch points,
        /// foreign or in-tree (a dock with the station's own recording as a second parent, or one
        /// the same-tree claim owns: a destination the tree docked with earlier), whose target is
        /// the focus station (<see cref="MissionPeriodicity.IsSameAnchorIdentity"/>) and that has a
        /// parent inside a member window that is not the station (the carrier).
        /// <paramref name="dock"/> is that dock, read like the origin undock: the carrier's
        /// position, the docked stack's velocity after it, else the station's own recording (the
        /// dock's other parent, the claimed recording, or a recording from another tree).
        /// <paramref name="candidate"/> is the carrier's foreign-anchored approach run to that dock
        /// when it has one (<see cref="StationApproachPlanBuilder.FindApproachRun"/>, so the lock's
        /// meeting instant and the approach plan's agree), else the dock. Foreign docks with other
        /// stations are counted in <paramref name="ignoredDocks"/>. False with
        /// <paramref name="reason"/> when no such dock is in the windows. Pure apart from the
        /// installed link rule (the claim walk may write its own SameTreeDock summary line).
        /// </summary>
        internal static bool TryFindFocusedStation(
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed,
            in StationLockFocus focus,
            out StationMeetingCandidate candidate,
            out StationMeetingCandidate dock,
            out int ignoredDocks,
            out string reason)
        {
            candidate = default;
            dock = default;
            ignoredDocks = 0;
            reason = null;
            if (tree?.BranchPoints == null || memberWindows == null || committed == null || !focus.IsSet)
            {
                reason = "no tree or no route destination";
                return false;
            }

            List<StationMeetingCandidate> foreign = FindForeignDocks(tree, memberWindows, committed);
            for (int i = 0; i < foreign.Count; i++)
                if (!MissionPeriodicity.IsSameAnchorIdentity(
                        focus.StationPid, focus.StationGuid, foreign[i].StationPid, foreign[i].StationGuid))
                    ignoredDocks++;

            BranchPoint best = null;
            Recording bestCarrier = null;
            string bestGuid = null;
            double bestDelta = double.PositiveInfinity;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (bp == null || bp.Type != BranchPointType.Dock || bp.TargetVesselPersistentId == 0
                    || string.IsNullOrEmpty(bp.Id) || bp.ParentRecordingIds == null)
                    continue;
                double delta = Math.Abs(bp.UT - focus.DockUT);
                if (!(delta <= DestinationDockMatchSeconds) || delta >= bestDelta)
                    continue;
                string partnerGuid = ResolveDockPartnerGuid(tree, bp);
                if (!MissionPeriodicity.IsSameAnchorIdentity(
                        focus.StationPid, focus.StationGuid, bp.TargetVesselPersistentId, partnerGuid))
                    continue;
                Recording carrier = FindDockCarrier(tree, bp, memberWindows, committed, focus);
                if (carrier == null)
                    continue;
                best = bp;
                bestCarrier = carrier;
                bestGuid = partnerGuid;
                bestDelta = delta;
            }
            if (best == null)
            {
                reason = "route destination dock not in the windows (station pid=" +
                    focus.StationPid.ToString(CultureInfo.InvariantCulture) + " dockUT=" +
                    focus.DockUT.ToString("F2", CultureInfo.InvariantCulture) + ")";
                return false;
            }

            string stationGuid = !string.IsNullOrEmpty(bestGuid) ? bestGuid : focus.StationGuid;
            dock = new StationMeetingCandidate
            {
                Origin = StationMeetingOrigin.DockBranchPoint,
                StationPid = best.TargetVesselPersistentId,
                StationGuid = stationGuid,
                Carrier = bestCarrier,
                UT = best.UT,
                BranchPointId = best.Id,
                ForeignDockCount = foreign.Count,
                DockedStack = FindDockedStack(tree, best),
                StationRecording = FindInTreeStationRecording(tree, best, bestCarrier, focus)
                    ?? FindStationRecording(tree, committed, best, stationGuid),
            };

            candidate = dock;
            GhostPlaybackLogic.LoopUnit.MemberWindow win;
            if (TryFindMemberWindow(memberWindows, committed, bestCarrier.RecordingId, out _, out win)
                && StationApproachPlanBuilder.FindApproachRun(
                    bestCarrier, win, dock.StationPid, stationGuid, Math.Min(dock.UT, win.EndUT),
                    out int firstSection, out _))
            {
                TrackSection first = bestCarrier.TrackSections[firstSection];
                candidate = new StationMeetingCandidate
                {
                    Origin = StationMeetingOrigin.RelativeSection,
                    StationPid = dock.StationPid,
                    StationGuid = stationGuid,
                    Carrier = bestCarrier,
                    Section = first,
                    OwnerIsStation = false,
                    UT = Math.Max(first.startUT, win.StartUT),
                    BranchPointId = best.Id,
                    ForeignDockCount = foreign.Count,
                };
            }
            return true;
        }

        /// <summary>
        /// The first dock with the station (<paramref name="pid"/>, <paramref name="guid"/>) at or after
        /// <paramref name="fromUT"/>, found by its time as a route's destination is: also one with a
        /// station of the flight's own tree, which <see cref="FindForeignDocks"/> never returns. Pure.
        /// </summary>
        internal static bool TryFindDockWithStation(
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, uint pid, string guid, double fromUT,
            out StationMeetingCandidate dock)
        {
            dock = default;
            if (tree?.BranchPoints == null)
                return false;
            bool found = false;
            foreach (BranchPoint bp in tree.BranchPoints)
            {
                if (bp == null || bp.Type != BranchPointType.Dock || bp.UT < fromUT - WindowEpsilonSeconds
                    || (found && bp.UT >= dock.UT))
                    continue;
                var at = new StationLockFocus { StationPid = pid, StationGuid = guid, DockUT = bp.UT };
                if (!TryFindFocusedStation(tree, memberWindows, committed, at,
                        out _, out StationMeetingCandidate here, out _, out _))
                    continue;
                dock = here;
                found = true;
            }
            return found;
        }

        // The destination dock's carrier: a parent inside a member window covering the dock that
        // is not the station itself (by the focus identity or the dock's own target). A two-parent
        // dock's other parent is the station's own in-tree recording.
        private static Recording FindDockCarrier(
            RecordingTree tree, BranchPoint bp,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, in StationLockFocus focus)
        {
            for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
            {
                if (!TryFindMemberWindow(memberWindows, committed, bp.ParentRecordingIds[p],
                        out Recording parent, out GhostPlaybackLogic.LoopUnit.MemberWindow win))
                    continue;
                if (parent.IsDebris
                    || bp.UT < win.StartUT - WindowEpsilonSeconds || bp.UT > win.EndUT + WindowEpsilonSeconds)
                    continue;
                if (MissionPeriodicity.IsSameAnchorIdentity(
                        focus.StationPid, focus.StationGuid, parent.VesselPersistentId, parent.RecordedVesselGuid))
                    continue;
                if (parent.VesselPersistentId == bp.TargetVesselPersistentId
                    && !VesselLaunchIdentity.GuidsConclusivelyDiffer(parent.RecordedVesselGuid, bp.TargetVesselGuid))
                    continue;
                return parent;
            }
            return null;
        }

        // The destination's own recording in the tree around an in-tree dock: the dock's other
        // parent (the station piece an earlier undock put in the tree), else the recording the
        // same-tree claim names. Null for a foreign dock.
        private static Recording FindInTreeStationRecording(
            RecordingTree tree, BranchPoint bp, Recording carrier, in StationLockFocus focus)
        {
            if (tree.Recordings == null)
                return null;
            Recording other = null;
            for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
            {
                string id = bp.ParentRecordingIds[p];
                if (string.IsNullOrEmpty(id)
                    || (carrier != null && string.Equals(id, carrier.RecordingId, StringComparison.Ordinal))
                    || !tree.Recordings.TryGetValue(id, out Recording rec) || rec == null || rec.IsDebris)
                    continue;
                if (MissionPeriodicity.IsSameAnchorIdentity(
                        focus.StationPid, focus.StationGuid, rec.VesselPersistentId, rec.RecordedVesselGuid))
                    return rec;
                if (other == null)
                    other = rec;
            }
            if (other != null)
                return other;
            List<SameTreeDockClaim> claims = MissionCrossTreeDock.FindSameTreeDockClaims(tree);
            for (int i = 0; i < claims.Count; i++)
            {
                if (!string.Equals(claims[i].BranchPointId, bp.Id, StringComparison.Ordinal)
                    || string.IsNullOrEmpty(claims[i].ClaimedRecordingId))
                    continue;
                if (tree.Recordings.TryGetValue(claims[i].ClaimedRecordingId, out Recording claimed)
                    && claimed != null)
                    return claimed;
            }
            return null;
        }

        private static bool TryFindRelativeSection(
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed,
            uint stationPid,
            out StationMeetingCandidate candidate)
        {
            candidate = default;
            bool found = false;
            foreach (var kv in memberWindows)
            {
                if (kv.Key < 0 || kv.Key >= committed.Count)
                    continue;
                Recording rec = committed[kv.Key];
                if (rec?.TrackSections == null || rec.IsDebris
                    || !string.IsNullOrEmpty(rec.ParentAnchorRecordingId))
                    continue;
                GhostPlaybackLogic.LoopUnit.MemberWindow win = kv.Value;
                for (int i = 0; i < rec.TrackSections.Count; i++)
                {
                    TrackSection sec = rec.TrackSections[i];
                    if (sec.referenceFrame != ReferenceFrame.Relative)
                        continue;
                    double start = Math.Max(sec.startUT, win.StartUT);
                    double end = Math.Min(sec.endUT, win.EndUT);
                    if (end <= start)
                        continue;
                    if (found && start >= candidate.UT)
                        continue;

                    uint anchorPid = sec.anchorVesselId;
                    string anchorGuid = null;
                    Recording anchorRec = MissionPeriodicity.FindCommittedRecordingById(
                        committed, sec.anchorRecordingId);
                    if (anchorPid == 0 && anchorRec != null)
                        anchorPid = anchorRec.VesselPersistentId;
                    if (anchorRec != null && anchorRec.VesselPersistentId == anchorPid)
                        anchorGuid = anchorRec.RecordedVesselGuid;
                    else if (ForeignAnchorSection.IsForeignAnchored(sec, rec.LoopAnchorVesselId))
                        anchorGuid = ForeignAnchorList.FindGuid(rec.ForeignAnchors, anchorPid, sec.startUT);

                    bool ownerIsStation = rec.VesselPersistentId == stationPid;
                    if (!ownerIsStation && anchorPid != stationPid)
                        continue;

                    candidate = new StationMeetingCandidate
                    {
                        Origin = StationMeetingOrigin.RelativeSection,
                        StationPid = stationPid,
                        StationGuid = ownerIsStation ? rec.RecordedVesselGuid : anchorGuid,
                        Carrier = rec,
                        Section = sec,
                        OwnerIsStation = ownerIsStation,
                        UT = start,
                    };
                    found = true;
                }
            }
            return found;
        }

        private static int CollectForeignDocks(
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed,
            out StationMeetingCandidate earliest)
        {
            earliest = default;
            List<StationMeetingCandidate> docks = FindForeignDocks(tree, memberWindows, committed);
            if (docks.Count == 0)
                return 0;
            earliest = docks[0];
            return docks.Count;
        }

        /// <summary>
        /// Every Dock branch point inside the included member windows whose partner is outside
        /// the mission, earliest first (ties by branch point id). A dock qualifies when its single
        /// parent is a member, its target pid is set, the target is not the docking vessel
        /// itself, no recording of the tree claims it (<see cref="MissionCrossTreeDock.FindSameTreeDockClaims"/>:
        /// the mission's own launch line and every other own vessel that existed before the dock),
        /// and no DEBRIS recording of the tree that existed before the dock carries the target pid
        /// with a launch guid that does not conclusively differ (debris never claims a dock, so a
        /// pid-only dock whose pid collides with the mission's own debris is ambiguous and fails
        /// closed). Shared by the step-1 measurement and the step-3 dock constraint source. Pure
        /// (the claim walk may write its own SameTreeDock summary line).
        /// </summary>
        internal static List<StationMeetingCandidate> FindForeignDocks(
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed)
        {
            var result = new List<StationMeetingCandidate>();
            if (tree?.BranchPoints == null || tree.BranchPoints.Count == 0
                || memberWindows == null || committed == null)
                return result;

            // A tree with no Dock branch point never reaches the claim walk. A tree that has one may
            // repeat the walk's own SameTreeDock summary line when it finds claims: silencing it
            // would mean writing MissionCrossTreeDock's static from this type.
            bool anyDock = false;
            for (int b = 0; b < tree.BranchPoints.Count && !anyDock; b++)
                anyDock = tree.BranchPoints[b] != null && tree.BranchPoints[b].Type == BranchPointType.Dock;
            if (!anyDock)
                return result;

            var claimedBranchPoints = new HashSet<string>(StringComparer.Ordinal);
            List<SameTreeDockClaim> claims = MissionCrossTreeDock.FindSameTreeDockClaims(tree);
            for (int i = 0; i < claims.Count; i++)
                claimedBranchPoints.Add(claims[i].BranchPointId);

            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (bp == null || bp.Type != BranchPointType.Dock
                    || bp.TargetVesselPersistentId == 0
                    || string.IsNullOrEmpty(bp.Id)
                    || bp.ParentRecordingIds == null || bp.ParentRecordingIds.Count != 1
                    || claimedBranchPoints.Contains(bp.Id))
                    continue;
                if (!TryFindMemberWindow(memberWindows, committed, bp.ParentRecordingIds[0],
                        out Recording parent, out GhostPlaybackLogic.LoopUnit.MemberWindow win))
                    continue;
                if (bp.UT < win.StartUT - WindowEpsilonSeconds || bp.UT > win.EndUT + WindowEpsilonSeconds)
                    continue;
                if (parent.VesselPersistentId == bp.TargetVesselPersistentId
                    && !VesselLaunchIdentity.GuidsConclusivelyDiffer(
                        parent.RecordedVesselGuid, bp.TargetVesselGuid))
                    continue; // the docking vessel itself, never a partner

                string partnerGuid = ResolveDockPartnerGuid(tree, bp);
                if (IsOwnDebrisTarget(tree, bp, partnerGuid))
                    continue;

                result.Add(new StationMeetingCandidate
                {
                    Origin = StationMeetingOrigin.DockBranchPoint,
                    StationPid = bp.TargetVesselPersistentId,
                    StationGuid = partnerGuid,
                    Carrier = parent,
                    UT = bp.UT,
                    BranchPointId = bp.Id,
                    DockedStack = FindDockedStack(tree, bp),
                    StationRecording = FindStationRecording(tree, committed, bp, partnerGuid),
                });
            }
            result.Sort((a, c) =>
            {
                int cmp = a.UT.CompareTo(c.UT);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.BranchPointId, c.BranchPointId);
            });
            return result;
        }

        // A debris recording of the tree, existing before the dock, that carries the dock's
        // target pid with a launch guid not conclusively differing from the partner's: the dock
        // may be with the mission's own debris (or the pid collides with it), so it never names
        // a foreign station. A half a docking port let go before (Recording.UndockedHalf) was a ship of its
        // own when it was docked with, and stays the station it was.
        internal static bool IsOwnDebrisTarget(RecordingTree tree, BranchPoint bp, string partnerGuid)
        {
            if (tree.Recordings == null)
                return false;
            foreach (var rec in tree.Recordings.Values)
            {
                if (rec == null || !rec.IsDebris || rec.UndockedHalf
                    || rec.VesselPersistentId != bp.TargetVesselPersistentId)
                    continue;
                if (!(rec.StartUT < bp.UT - WindowEpsilonSeconds))
                    continue;
                if (VesselLaunchIdentity.GuidsConclusivelyDiffer(rec.RecordedVesselGuid, partnerGuid))
                    continue;
                return true;
            }
            return false;
        }

        // The dock's merged child (the docked stack): the one child recording of the branch point.
        private static Recording FindDockedStack(RecordingTree tree, BranchPoint bp)
        {
            if (bp.ChildRecordingIds == null || bp.ChildRecordingIds.Count != 1 || tree.Recordings == null
                || string.IsNullOrEmpty(bp.ChildRecordingIds[0]))
                return null;
            return tree.Recordings.TryGetValue(bp.ChildRecordingIds[0], out Recording stack) ? stack : null;
        }

        // A committed recording of the station itself from another tree that covers the dock UT:
        // the target pid with a launch guid that does not conclusively differ from the partner's,
        // not debris. The earliest such recording in committed order.
        private static Recording FindStationRecording(
            RecordingTree tree, IReadOnlyList<Recording> committed, BranchPoint bp, string partnerGuid)
        {
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec == null || rec.IsDebris || rec.VesselPersistentId != bp.TargetVesselPersistentId
                    || JoinedFlight.HasPart(tree.Id, rec.TreeId)
                    || rec.StartUT > bp.UT + WindowEpsilonSeconds || rec.EndUT < bp.UT - WindowEpsilonSeconds)
                    continue;
                if (VesselLaunchIdentity.GuidsConclusivelyDiffer(rec.RecordedVesselGuid, partnerGuid))
                    continue;
                return rec;
            }
            return null;
        }

        // The partner's launch guid: the branch point's stamped guid, else the merged child's when
        // the partner survived as the merged vessel (it carries the target pid), else unknown
        // (the pid-only fallback). The FindSameTreeDockClaims rule.
        internal static string ResolveDockPartnerGuid(RecordingTree tree, BranchPoint bp)
        {
            if (!string.IsNullOrEmpty(bp.TargetVesselGuid))
                return bp.TargetVesselGuid;
            string mergedChildId = bp.ChildRecordingIds != null && bp.ChildRecordingIds.Count > 0
                ? bp.ChildRecordingIds[0]
                : null;
            if (string.IsNullOrEmpty(mergedChildId) || tree.Recordings == null
                || !tree.Recordings.TryGetValue(mergedChildId, out Recording merged) || merged == null)
                return null;
            return merged.VesselPersistentId == bp.TargetVesselPersistentId
                ? merged.RecordedVesselGuid
                : null;
        }

        private static bool TryFindMemberWindow(
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed,
            string recordingId,
            out Recording rec,
            out GhostPlaybackLogic.LoopUnit.MemberWindow win)
        {
            rec = null;
            win = default;
            foreach (var kv in memberWindows)
            {
                if (kv.Key < 0 || kv.Key >= committed.Count)
                    continue;
                Recording r = committed[kv.Key];
                if (r != null && string.Equals(r.RecordingId, recordingId, StringComparison.Ordinal))
                {
                    rec = r;
                    win = kv.Value;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Reads the meeting point of <paramref name="candidate"/>. False when the recorded data
        /// does not resolve (no covering section, unusable body constants).
        /// </summary>
        internal static bool TryReadMeetingPoint(
            in StationMeetingCandidate candidate, Func<string, BodyRotation?> bodies,
            out StationMeetingPoint meeting)
        {
            meeting = default;
            if (candidate.Origin == StationMeetingOrigin.RelativeSection)
                return StationMeetingPointMath.TryFromRelativeSection(
                    candidate.Section, candidate.UT, candidate.OwnerIsStation, bodies, out meeting);
            return StationMeetingPointMath.TryFromDockBranchPoint(
                candidate.Carrier, candidate.UT, candidate.DockedStack, candidate.StationRecording,
                bodies, out meeting);
        }

        /// <summary>The same meeting point with where the flight's recordings leave the station
        /// (<see cref="StationLeftOrbit"/>) and how far its ship can follow it (<see cref="StationReach"/>), which is what
        /// a live station is judged against. Without <paramref name="committed"/> a trimmed start of the ship's recording is
        /// not known.</summary>
        internal static bool TryReadMeetingPoint(
            in StationMeetingCandidate candidate, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IReadOnlyList<Recording> committed,
            IStationGeometrySource source, out StationMeetingPoint meeting)
        {
            if (!TryReadMeetingPoint(candidate, source.BodyRotationOf, out meeting))
                return false;
            StationLeftOrbit.AddTo(ref meeting, candidate, tree, windows, source.BodyRotationOf);
            meeting.Reach = StationReach.Of(candidate, tree, windows, committed, LaunchPlanRequest.LimitsOf(source as IBodyInfo));
            BodyRotation? body = source.BodyRotationOf(meeting.BodyName);
            if (body.HasValue)
            {
                meeting.BodyGravParameter = body.Value.GravParameter;
                meeting.BodyRadius = body.Value.Radius;
            }
            return true;
        }

        /// <summary>
        /// The first launch's station phase residual (seconds of station travel, in [0, T/2]):
        /// the ghost reaches the meeting point at E + offset + shift on the loop clock, and the
        /// live station passes it at E - bias + n T, so the residual is
        /// <c>CircularPhaseError(offset + shift + bias, T)</c>. With bias 0 it is the residual the
        /// period-only schedule scores (the station back where the recording left it after whole
        /// live periods). NaN on a NaN period or bias.
        /// </summary>
        internal static double FirstLaunchResidualSeconds(
            double offsetSeconds, double shiftSeconds, double biasSeconds, double periodSeconds)
        {
            if (double.IsNaN(periodSeconds) || double.IsNaN(biasSeconds) || double.IsNaN(offsetSeconds))
                return double.NaN;
            return MissionPeriodicity.CircularPhaseError(
                offsetSeconds + shiftSeconds + biasSeconds, periodSeconds);
        }

        /// <summary>
        /// Runs the whole measurement for one built unit and returns the log line (null when the
        /// mission meets no foreign station). <paramref name="constraintState"/> is what today's
        /// extraction did with a station: <c>emitted</c>, <c>rejected</c>, <c>none</c> or
        /// <c>skipped</c> (no extraction ran). With a route <paramref name="focus"/> the station is
        /// the route's destination alone (<see cref="TryFindFocusedStation"/>). Reads the live
        /// station once through <paramref name="source"/>; writes nothing.
        /// </summary>
        internal static string Measure(
            string missionName,
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed,
            string constraintState,
            uint emittedStationPid,
            bool phaseLocked,
            double firstLaunchUT,
            double spanStartUT,
            MissionRelaunchSchedule schedule,
            IStationGeometrySource source,
            StationLockFocus focus = default(StationLockFocus))
        {
            if (source == null)
                return null;
            StationMeetingCandidate candidate;
            if (focus.IsSet)
            {
                // A route's measurement line names only the station its lock would (plan 4.3).
                if (!TryFindFocusedStation(tree, memberWindows, committed, focus,
                        out candidate, out _, out _, out _))
                    return null;
            }
            else if (!TryFindStation(tree, memberWindows, committed, emittedStationPid, out candidate))
                return null;

            bool haveMeeting = TryReadMeetingPoint(candidate, tree, memberWindows, committed, source, out StationMeetingPoint meeting);
            StationOrbitMatchResult match = default;
            if (haveMeeting)
            {
                StationLiveOrbit live = source.ReadStationOrbit(candidate.StationPid, candidate.StationGuid);
                match = StationOrbitMatch.Classify(meeting, candidate.StationGuid, live);
            }

            double offset = firstLaunchUT - spanStartUT;
            double shift = 0.0;
            if (haveMeeting && schedule != null)
                schedule.TryGetLaunchEventShiftSeconds(0, meeting.UT, out shift);
            double residualAccepted = haveMeeting
                ? FirstLaunchResidualSeconds(offset, shift, 0.0, match.PeriodSeconds)
                : double.NaN;
            double residualLive = haveMeeting
                ? FirstLaunchResidualSeconds(offset, shift, match.BiasSeconds, match.PeriodSeconds)
                : double.NaN;

            return FormatLine(
                missionName, tree.Id, candidate, haveMeeting, meeting, match, constraintState,
                phaseLocked, firstLaunchUT, offset, shift, residualAccepted, residualLive);
        }

        /// <summary>
        /// The measurement line of a build whose station lock (step 3) already read the live
        /// station: the same tokens as <see cref="Measure"/>, then the lock's own (state, source,
        /// lead, tolerance, the accepted first launch's signed leftover, and whether no launch is
        /// scheduled yet). <c>residualAccepted</c> is the residual the schedule accepted: with the
        /// live bias when the lock holds, else the period-only one. Null when the mission meets no
        /// foreign station. Writes and reads nothing live.
        /// </summary>
        internal static string MeasureFromLock(
            string missionName,
            RecordingTree tree,
            in StationLockResult stationLock,
            string constraintState,
            bool phaseLocked,
            double firstLaunchUT,
            double spanStartUT,
            MissionRelaunchSchedule schedule)
        {
            if (!stationLock.HaveCandidate || tree == null)
                return null;
            bool haveMeeting = stationLock.HaveMeeting && stationLock.LiveRead;
            StationMeetingPoint meeting = stationLock.Meeting;
            StationOrbitMatchResult match = stationLock.Match;
            bool locked = stationLock.State == StationLockState.Locked;

            double offset = firstLaunchUT - spanStartUT;
            double shift = 0.0;
            if (haveMeeting && schedule != null)
                schedule.TryGetLaunchEventShiftSeconds(0, meeting.UT, out shift);
            double residualAccepted = haveMeeting
                ? FirstLaunchResidualSeconds(offset, shift, locked ? match.BiasSeconds : 0.0, match.PeriodSeconds)
                : double.NaN;
            double residualLive = haveMeeting
                ? FirstLaunchResidualSeconds(offset, shift, match.BiasSeconds, match.PeriodSeconds)
                : double.NaN;

            double leftover = double.NaN;
            if (schedule != null)
                schedule.TryGetStationLeftoverSeconds(0, out leftover);
            bool pending = schedule != null && schedule.IsPendingNoLaunch;

            string line = FormatLine(
                missionName, tree.Id, stationLock.Candidate, haveMeeting, meeting, match, constraintState,
                phaseLocked, firstLaunchUT, offset, shift, residualAccepted, residualLive);
            return line + StationPhaseLock.FormatLockTokens(stationLock) +
                " leftover=" + Num(leftover, "F2") + "s" +
                " noLaunchYet=" + (pending ? "True" : "False") +
                (stationLock.State != StationLockState.Locked && !string.IsNullOrEmpty(stationLock.Reason)
                    && stationLock.State != StationLockState.NotMatched
                    ? " lockReason='" + stationLock.Reason + "'"
                    : "");
        }

        internal static string FormatLine(
            string missionName, string treeId, in StationMeetingCandidate candidate,
            bool haveMeeting, in StationMeetingPoint meeting, in StationOrbitMatchResult match,
            string constraintState, bool phaseLocked, double firstLaunchUT,
            double offsetSeconds, double shiftSeconds, double residualAccepted, double residualLive)
        {
            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(512);
            sb.Append("StationMeeting: mission='").Append(missionName ?? "?")
              .Append("' tree=").Append(treeId ?? "?")
              .Append(" source=").Append(candidate.Origin == StationMeetingOrigin.RelativeSection
                  ? (candidate.OwnerIsStation ? "relative-owner" : "relative")
                  : "dock")
              .Append(" station=").Append(candidate.StationPid.ToString(ic))
              .Append(" guid=").Append(string.IsNullOrEmpty(candidate.StationGuid) ? "?" : candidate.StationGuid)
              .Append(" bp=").Append(candidate.BranchPointId ?? "-")
              .Append(" foreignDocks=").Append(candidate.ForeignDockCount.ToString(ic));
            if (haveMeeting)
            {
                sb.Append(" meeting=").Append(meeting.BodyName ?? "?")
                  .Append('@').Append(Num(meeting.UT, "F2"))
                  .Append(" lat=").Append(Num(meeting.Latitude, "F5"))
                  .Append(" lon=").Append(Num(meeting.Longitude, "F5"))
                  .Append(" alt=").Append(Num(meeting.Altitude, "F1"))
                  .Append(" class=").Append(match.Class.ToString());
            }
            else
            {
                sb.Append(" meeting=unresolved class=n/a");
            }
            sb.Append(" passUT=").Append(Num(match.PassUT, "F2", haveMeeting))
              .Append(" period=").Append(Num(match.PeriodSeconds, "F2", haveMeeting)).Append('s')
              .Append(" miss=").Append(Num(match.MissDistanceMeters, "F1", haveMeeting)).Append('m')
              .Append(" limit=").Append(Num(match.MoveLimitMeters, "F1", haveMeeting)).Append('m')
              .Append(" bias=").Append(Num(match.BiasSeconds, "F2", haveMeeting)).Append('s')
              .Append(" constraint=").Append(constraintState ?? "?")
              .Append(" phaseLocked=").Append(phaseLocked ? "True" : "False")
              .Append(" firstLaunchUT=").Append(Num(firstLaunchUT, "F2"))
              .Append(" offset=").Append(Num(offsetSeconds, "F2")).Append('s')
              .Append(" shift=").Append(Num(shiftSeconds, "F2")).Append('s')
              .Append(" residualAccepted=").Append(Num(residualAccepted, "F2")).Append('s')
              .Append(" residualLive=").Append(Num(residualLive, "F2")).Append('s')
              .Append(" speedDelta=").Append(WithUnit(Num(match.SpeedDeltaMetersPerSecond, "F3", haveMeeting), "m/s"))
              .Append(" speedLimit=").Append(Num(match.SpeedLimitMetersPerSecond, "F2", haveMeeting)).Append("m/s")
              .Append(" speedFrom=").Append(haveMeeting ? meeting.VelocitySource.ToString() : "n/a");
            if (haveMeeting && !string.IsNullOrEmpty(match.Reason))
                sb.Append(" reason='").Append(match.Reason).Append('\'');
            if (haveMeeting)
                sb.Append(StationLoopCancel.FormatAsLeft(match, meeting));
            return sb.ToString();
        }

        // "n/a" carries no unit (a log reader sees "speedDelta=n/a", not "n/am/s").
        private static string WithUnit(string value, string unit)
        {
            return value == "n/a" ? value : value + unit;
        }

        private static string Num(double v, string format, bool present = true)
        {
            if (!present || double.IsNaN(v) || double.IsInfinity(v))
                return "n/a";
            return v.ToString(format, CultureInfo.InvariantCulture);
        }
    }
}
