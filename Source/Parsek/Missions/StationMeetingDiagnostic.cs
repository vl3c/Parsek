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
        DockBranchPoint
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
            if (tree.BranchPoints == null || tree.BranchPoints.Count == 0)
                return 0;

            // A tree with no Dock branch point never reaches the claim walk. A tree that has one may
            // repeat the walk's own SameTreeDock summary line when it finds claims: silencing it
            // would mean writing MissionCrossTreeDock's static from this type.
            bool anyDock = false;
            for (int b = 0; b < tree.BranchPoints.Count && !anyDock; b++)
                anyDock = tree.BranchPoints[b] != null && tree.BranchPoints[b].Type == BranchPointType.Dock;
            if (!anyDock)
                return 0;

            var claimedBranchPoints = new HashSet<string>(StringComparer.Ordinal);
            List<SameTreeDockClaim> claims = MissionCrossTreeDock.FindSameTreeDockClaims(tree);
            for (int i = 0; i < claims.Count; i++)
                claimedBranchPoints.Add(claims[i].BranchPointId);

            int count = 0;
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

                count++;
                if (count > 1 && bp.UT >= earliest.UT)
                    continue;
                earliest = new StationMeetingCandidate
                {
                    Origin = StationMeetingOrigin.DockBranchPoint,
                    StationPid = bp.TargetVesselPersistentId,
                    StationGuid = ResolveDockPartnerGuid(tree, bp),
                    Carrier = parent,
                    UT = bp.UT,
                    BranchPointId = bp.Id,
                };
            }
            return count;
        }

        // The partner's launch guid: the branch point's stamped guid, else the merged child's when
        // the partner survived as the merged vessel (it carries the target pid), else unknown
        // (the pid-only fallback). The FindSameTreeDockClaims rule.
        private static string ResolveDockPartnerGuid(RecordingTree tree, BranchPoint bp)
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
                candidate.Carrier, candidate.UT, bodies, out meeting);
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
        /// <c>skipped</c> (no extraction ran). Reads the live station once through
        /// <paramref name="source"/>; writes nothing.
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
            IStationGeometrySource source)
        {
            if (source == null)
                return null;
            if (!TryFindStation(tree, memberWindows, committed, emittedStationPid,
                    out StationMeetingCandidate candidate))
                return null;

            bool haveMeeting = TryReadMeetingPoint(candidate, source.BodyRotationOf, out StationMeetingPoint meeting);
            StationOrbitMatchResult match = default;
            if (haveMeeting)
            {
                StationLiveOrbit live = source.ReadStationOrbit(candidate.StationPid);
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
              .Append(" residualLive=").Append(Num(residualLive, "F2")).Append('s');
            if (haveMeeting && !string.IsNullOrEmpty(match.Reason))
                sb.Append(" reason='").Append(match.Reason).Append('\'');
            return sb.ToString();
        }

        private static string Num(double v, string format, bool present = true)
        {
            if (!present || double.IsNaN(v) || double.IsInfinity(v))
                return "n/a";
            return v.ToString(format, CultureInfo.InvariantCulture);
        }
    }
}
