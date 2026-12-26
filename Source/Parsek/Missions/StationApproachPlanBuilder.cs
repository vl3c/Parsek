using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    // Step 5 of the looped station dock (todo LOOPED-DOCK-LIVE-STATION, plan section 2.4): what a
    // station-locked mission unit carries for the ship that docks with the station outside the
    // mission. Built once per unit build from what step 3's lock found; the flight engine reads it
    // (GhostPlaybackEngine.StationApproach.cs). Pure over the tree and the committed list.

    internal static class StationApproachPlanBuilder
    {
        private const double WindowEpsilonSeconds = 1e-3;

        /// <summary>
        /// The station approach plan of a station-locked mission unit, or null with
        /// <paramref name="reason"/> when the unit carries none: the lock is not Locked, the
        /// schedule is not station-locked, no Dock branch point with the locked station sits in a
        /// member window, or the docking member has no lead stretch and no approach run. A supply
        /// route's lock names its destination dock (<see cref="StationLockResult.Dock"/>, lock plan gap 9): the plan
        /// docks there, in the tree or out of it, with the carrier the lock found; every other
        /// unit takes the first foreign dock with the station. The docking member (the
        /// carrier) is that dock's parent that is not the station; a run of foreign-anchored Relative sections of the
        /// carrier, anchored to the station and running to the dock, makes the plan a live
        /// approach (the run's first start is the meeting instant), anything else timing only (the
        /// meeting instant is the dock). The dock and every run piece match the station through
        /// the link-aware identity rule the lock uses (<see cref="StationPhaseLock.IsSameStation"/>).
        /// Pure apart from the installed link rule.
        /// </summary>
        internal static LoopStationApproachPlan TryBuild(
            in StationLockResult stationLock,
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed,
            MissionRelaunchSchedule schedule,
            out string reason)
        {
            if (stationLock.State == StationLockState.Locked && (schedule == null || !schedule.IsStationLocked))
            {
                reason = "no station-locked schedule";
                return null;
            }
            return Read(stationLock, tree, memberWindows, committed, out reason);
        }

        /// <summary>The plan of <see cref="TryBuild"/> before there is a schedule: what a station-locked one
        /// will hide after the dock. Pure apart from the installed link rule.</summary>
        internal static LoopStationApproachPlan Read(
            in StationLockResult stationLock,
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed,
            out string reason)
        {
            reason = null;
            if (stationLock.State != StationLockState.Locked || !stationLock.HaveCandidate)
            {
                reason = "station not locked (" + stationLock.State.ToString() + ")";
                return null;
            }
            if (tree == null || memberWindows == null || committed == null)
            {
                reason = "no tree";
                return null;
            }

            StationMeetingCandidate candidate = stationLock.Candidate;
            StationMeetingCandidate dock = default;
            bool haveDock = false;
            if (stationLock.RouteFocus && stationLock.HaveDock)
            {
                // The route's own destination dock, found by its UT (a second visit, or a dock
                // whose other parent is the station's in-tree recording, which no foreign-dock
                // walk returns).
                dock = stationLock.Dock;
                haveDock = dock.Carrier != null && !string.IsNullOrEmpty(dock.BranchPointId);
                if (!haveDock)
                {
                    reason = "the route's destination dock has no carrier";
                    return null;
                }
            }
            else
            {
                List<StationMeetingCandidate> docks =
                    StationMeetingDiagnostic.FindForeignDocks(tree, memberWindows, committed);
                for (int i = 0; i < docks.Count && !haveDock; i++)
                {
                    if (!StationPhaseLock.IsSameStation(candidate.StationPid, candidate.StationGuid, docks[i]))
                        continue;
                    dock = docks[i];
                    haveDock = true;
                }
                // A station of the flight's own tree. The rest of the flight is drawn: only the docked
                // stretch is the station's.
                if (!haveDock)
                    haveDock = StationMeetingDiagnostic.TryFindDockWithStation(
                        tree, memberWindows, committed, candidate.StationPid, candidate.StationGuid, candidate.UT, out dock);
            }
            if (!haveDock)
            {
                reason = "no Dock branch point with station pid="
                    + candidate.StationPid.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " in a member window";
                return null;
            }

            LoopStationApproachPlan plan = BuildForDock(
                dock, candidate.StationPid,
                !string.IsNullOrEmpty(candidate.StationGuid) ? candidate.StationGuid : dock.StationGuid,
                stationLock.LeadSeconds, tree, memberWindows, committed, out reason);
            if (plan != null)
                plan.AsRecorded = stationLock.AsRecorded;
            return plan;
        }

        /// <summary>
        /// The approach at the dock a route's leg on from its destination ends at, or null with
        /// <paramref name="reason"/>: <paramref name="reading"/> is that dock's own live reading
        /// (<see cref="StationOriginLock.ReadDock"/>), whose station must match.
        /// <paramref name="previous"/> is the approach at the destination, null when it has none.
        /// Refused after it: a carrier that flies before that dock, or one its station hides (the
        /// ship then kept that station's identity). Pure apart from the installed link rule.
        /// </summary>
        internal static LoopStationApproachPlan TryBuildLater(
            in StationLockResult reading, int laterDock, LoopStationApproachPlan previous,
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, out string reason)
        {
            if (!reading.HaveDock || reading.Match.Class != StationOrbitClass.Match || !reading.LiveRead)
            {
                reason = "the later dock's station does not match (" + reading.State.ToString() + ")";
                return null;
            }
            if (tree == null || memberWindows == null || committed == null)
            {
                reason = "no tree";
                return null;
            }
            LoopStationApproachPlan plan = BuildForDock(
                reading.Dock, reading.Dock.StationPid, reading.Dock.StationGuid, reading.LeadSeconds,
                tree, memberWindows, committed, out reason);
            if (plan == null)
                return null;
            if (previous != null
                && (memberWindows[plan.CarrierIndex].StartUT < previous.DockUT - WindowEpsilonSeconds
                    || previous.IsHiddenAfterDock(plan.CarrierIndex)))
            {
                reason = "the docking recording does not leave the previous station";
                return null;
            }
            plan.LaterDock = laterDock;
            plan.AsRecorded = reading.AsRecorded;
            return plan;
        }

        /// <summary>
        /// The start station of a loop whose launches stand on that station's laps: the approach at the
        /// dock the ship flies up to it at (<see cref="MissionTrip.StartDockUT"/>), else, for a flight that
        /// begins docked or after its undock, a plan no member flies that only hides what the recording
        /// has of the station. Null with <paramref name="reason"/> when there is neither.
        /// Pure apart from the installed link rule.
        /// </summary>
        internal static LoopStationApproachPlan TryBuildStart(
            MissionTrip trip, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, bool asRecorded, out string reason)
        {
            reason = "no tree or no start station";
            StationLockFocus start = trip?.StartFocus ?? StationLockFocus.None;
            if (tree == null || memberWindows == null || committed == null || !start.IsSet)
                return null;
            LoopStationApproachPlan plan = null;
            if (trip.StartDockFocus.IsSet
                && StationMeetingDiagnostic.TryFindFocusedStation(
                    tree, memberWindows, committed, trip.StartDockFocus, out _, out StationMeetingCandidate dock, out _, out reason))
                plan = BuildForDock(
                    dock, start.StationPid, !string.IsNullOrEmpty(start.StationGuid) ? start.StationGuid : dock.StationGuid,
                    double.NaN, tree, memberWindows, committed, out reason);
            if (plan == null)
            {
                int[] hidden = CollectStationMembers(
                    tree, DockedBefore(tree, StationOriginLock.FindOriginUndock(tree, start.DockUT)), memberWindows,
                    committed, -1, start.StationPid, start.StationGuid);
                if (hidden.Length == 0)
                {
                    reason = "nothing of the start station is drawn";
                    return null;
                }
                plan = new LoopStationApproachPlan
                {
                    Mode = StationApproachMode.TimingOnly,
                    StationPid = start.StationPid,
                    StationGuid = start.StationGuid,
                    HiddenAfterDockMembers = hidden,
                };
            }
            plan.IsStartDock = true;
            plan.AsRecorded = asRecorded;
            return plan;
        }

        // The docked stack an undock splits, with its pieces before that one: the recording is cut where a
        // kerbal goes out and where the optimizer splits it.
        private static List<string> DockedBefore(RecordingTree tree, BranchPoint undock)
        {
            var ids = new List<string>();
            var next = new Queue<string>(undock?.ParentRecordingIds ?? new List<string>());
            while (next.Count > 0)
            {
                string id = next.Dequeue();
                if (string.IsNullOrEmpty(id) || ids.Contains(id)
                    || !tree.Recordings.TryGetValue(id, out Recording rec) || rec == null)
                    continue;
                ids.Add(id);
                if (!string.IsNullOrEmpty(rec.ChainId))
                    foreach (Recording other in tree.Recordings.Values)
                        if (other != null && string.Equals(other.ChainId, rec.ChainId, StringComparison.Ordinal)
                            && other.ChainBranch == rec.ChainBranch && other.ChainIndex < rec.ChainIndex)
                            next.Enqueue(other.RecordingId);
                BranchPoint before = string.IsNullOrEmpty(rec.ParentBranchPointId)
                    ? null : FindBranchPoint(tree, rec.ParentBranchPointId);
                if (before?.ParentRecordingIds == null || before.Type != BranchPointType.EVA)
                    continue;
                foreach (string parent in before.ParentRecordingIds)
                    if (parent != null && tree.Recordings.TryGetValue(parent, out Recording pair) && pair != null
                        && StaysDocked(tree, pair, before.Type, id))
                        next.Enqueue(parent);
            }
            return ids;
        }

        // The approach at one dock with one station.
        private static LoopStationApproachPlan BuildForDock(
            in StationMeetingCandidate dock, uint stationPid, string stationGuid, double lead,
            RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, out string reason)
        {
            reason = null;
            int carrierIndex = FindMemberIndex(memberWindows, committed, dock.Carrier?.RecordingId);
            if (carrierIndex < 0)
            {
                reason = "the docking recording is not a member";
                return null;
            }
            Recording carrier = committed[carrierIndex];
            GhostPlaybackLogic.LoopUnit.MemberWindow win = memberWindows[carrierIndex];
            double dockUT = Math.Min(dock.UT, win.EndUT);
            var plan = new LoopStationApproachPlan
            {
                StationPid = stationPid,
                StationGuid = stationGuid,
                CarrierIndex = carrierIndex,
                CarrierRecordingId = carrier.RecordingId,
                DockUT = dockUT,
                DockBranchPointId = dock.BranchPointId,
            };

            if (FindApproachRun(carrier, win, plan.StationPid, stationGuid, dockUT,
                    out int firstSection, out int lastSection))
            {
                TrackSection firstSec = carrier.TrackSections[firstSection];
                TrackSection lastSec = carrier.TrackSections[lastSection];
                plan.Mode = StationApproachMode.LiveApproach;
                plan.SectionIndex = firstSection;
                plan.LastSectionIndex = lastSection;
                plan.SectionStartUT = firstSec.startUT;
                plan.SectionEndUT = lastSec.endUT;
                plan.MeetingUT = Math.Max(firstSec.startUT, win.StartUT);
                plan.HandOverEndUT = LoopStationAnchor.ComputeHandOverEndUT(
                    LoopStationAnchor.CollectRunFrames(carrier.TrackSections, firstSection, lastSection),
                    plan.MeetingUT, lastSec.endUT, dockUT);
                plan.StationName = ForeignAnchorName(carrier, firstSec.anchorVesselId, firstSec.startUT)
                    ?? ForeignAnchorName(carrier, plan.StationPid, firstSec.startUT);
            }
            else if (TryBuildReanchoredRun(tree, carrier, win, dock, plan.StationPid, stationGuid, dockUT,
                         out int reFirst, out int reLast, out List<TrajectoryPoint> reFrames, out string reFrom)
                     && LoopStationAnchor.ComputeReanchoredStretches(
                         carrier.TrackSections[reFirst].startUT, win.StartUT, dockUT,
                         out double reMeeting, out double reHandOverEnd))
            {
                // The approach was recorded against another vessel (the station a route ship
                // undocked from): its frames, turned into the station's own frame from where the
                // recording has the station at the dock, carry the hand-over onto the live
                // station (todo ROUTE-APPROACH-ANCHORED-TO-START-STATION).
                TrackSection firstSec = carrier.TrackSections[reFirst];
                TrackSection lastSec = carrier.TrackSections[reLast];
                plan.Mode = StationApproachMode.LiveApproach;
                plan.SectionIndex = reFirst;
                plan.LastSectionIndex = reLast;
                plan.SectionStartUT = firstSec.startUT;
                plan.SectionEndUT = lastSec.endUT;
                plan.MeetingUT = reMeeting;
                plan.HandOverEndUT = reHandOverEnd;
                plan.ReanchoredFrames = reFrames;
                plan.ReanchoredFrom = reFrom;
            }
            else if (StationApproachInversion.TryBuild(
                         tree, carrier, dock.BranchPointId, plan.StationPid, stationGuid, dockUT,
                         out StationApproachInversion.Run turned, out string refusal))
            {
                plan.Mode = StationApproachMode.LiveApproach;
                plan.SectionIndex = turned.FirstSection;
                plan.LastSectionIndex = turned.LastSection;
                plan.SectionStartUT = turned.StartUT;
                plan.SectionEndUT = carrier.TrackSections[turned.LastSection].endUT;
                plan.MeetingUT = Math.Max(turned.StartUT, win.StartUT);
                plan.HandOverEndUT = LoopStationAnchor.ComputeHandOverEndUT(
                    turned.Frames, plan.MeetingUT, plan.SectionEndUT, dockUT);
                plan.ReanchoredFrames = turned.Frames;
                plan.ReanchoredFrom = StationApproachInversion.Describe(turned);
                plan.IsTurnedRound = true;
            }
            else
            {
                ParsekLog.VerboseRateLimited(LoopStationAnchor.Tag, "approach-timing-only|" + carrier.RecordingId,
                    "approach drawn as recorded: rec=" + carrier.RecordingId + " stationPid="
                    + stationPid.ToString(System.Globalization.CultureInfo.InvariantCulture) + " reason=" + refusal, 5.0);
                plan.Mode = StationApproachMode.TimingOnly;
                plan.MeetingUT = dockUT;
            }

            double rampStart = !double.IsNaN(lead) && !double.IsInfinity(lead) && lead > 0.0
                ? plan.MeetingUT - lead
                : win.StartUT;
            plan.RampStartUT = Math.Max(rampStart, win.StartUT);
            // A docking recording that starts on the approach run (a body's low-orbit edge cut the
            // flight there) has nowhere to take up the launch's error, but its hand-over still
            // takes the ship onto the live station.
            bool handOverOnly = plan.Mode == StationApproachMode.LiveApproach && plan.RampStartUT == plan.MeetingUT;
            if (!handOverOnly && !(plan.MeetingUT - plan.RampStartUT > 0.0))
            {
                reason = "no lead stretch before the meeting instant";
                return null;
            }

            plan.HiddenAfterDockMembers = CollectAfterDockMembers(
                tree, dock.BranchPointId, memberWindows, committed, carrierIndex, plan.StationPid, stationGuid);
            StationDockedHoldBuilder.SetHold(plan, tree, memberWindows, committed);
            return plan;
        }

        /// <summary>
        /// The carrier's approach run: the contiguous foreign-anchored Relative sections anchored
        /// to the station (<see cref="IsStationSection"/>) whose last one starts before the dock
        /// and runs to it (ends within <see cref="LoopStationAnchor.SectionReachesDockToleranceSeconds"/>),
        /// walked back while the previous section is another piece on the station starting no more
        /// than <see cref="LoopStationAnchor.RunGapToleranceSeconds"/> before this one, inside the
        /// member window. The recorder closes the Relative section at every environment change (a
        /// braking burn, say), so one approach is stored as several pieces: the meeting is the
        /// first piece's start. A piece that starts at or before the member window's start is not
        /// added (a carrier whose recording begins mid-approach keeps the later pieces as its run,
        /// so the meeting leaves a lead stretch inside the window). The run as a whole needs anchor-local frames and a piece with two
        /// body-fixed samples; a short piece inside it is carried by its neighbours. False when
        /// none. Pure apart from the installed link rule.
        /// </summary>
        internal static bool FindApproachRun(
            Recording carrier, GhostPlaybackLogic.LoopUnit.MemberWindow win,
            uint stationPid, string stationGuid, double dockUT,
            out int firstSection, out int lastSection)
        {
            firstSection = -1;
            lastSection = -1;
            if (carrier?.TrackSections == null)
                return false;
            List<TrackSection> sections = carrier.TrackSections;
            int last = -1;
            for (int i = 0; i < sections.Count; i++)
            {
                TrackSection sec = sections[i];
                if (!IsStationSection(carrier, sec, stationPid, stationGuid))
                    continue;
                if (!(sec.startUT < dockUT) || sec.endUT < win.StartUT + WindowEpsilonSeconds)
                    continue;
                if (sec.endUT < dockUT - LoopStationAnchor.SectionReachesDockToleranceSeconds)
                    continue;
                last = i;
            }
            if (last < 0)
                return false;
            int first = last;
            while (first > 0)
            {
                TrackSection prev = sections[first - 1];
                TrackSection cur = sections[first];
                if (!IsStationSection(carrier, prev, stationPid, stationGuid)
                    || prev.endUT < win.StartUT + WindowEpsilonSeconds
                    || prev.startUT <= win.StartUT + WindowEpsilonSeconds
                    || cur.startUT - prev.endUT > LoopStationAnchor.RunGapToleranceSeconds
                    || prev.startUT > cur.startUT)
                    break;
                first--;
            }
            int frames = 0;
            bool haveShadow = false;
            for (int k = first; k <= last; k++)
            {
                TrackSection sec = sections[k];
                if (sec.frames != null)
                    frames += sec.frames.Count;
                if (sec.bodyFixedFrames != null && sec.bodyFixedFrames.Count >= 2)
                    haveShadow = true;
            }
            if (frames == 0 || !haveShadow)
                return false;
            firstSection = first;
            lastSection = last;
            return true;
        }

        /// <summary>
        /// How long before its dock the docking ship was last farther from the station than
        /// <see cref="LoopStationAnchor.DockingApproachMeters"/>, on the approach run the plan at
        /// that dock is drawn from. 0 when the ship has no such run or never was that far on it.
        /// <paramref name="hasNoLead"/>: its recording starts on that run, so the plan has no
        /// stretch to take up a launch's error in. Pure apart from the installed link rule.
        /// </summary>
        internal static double ReadFinalSeconds(
            in StationMeetingCandidate dock,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed, out bool hasNoLead)
        {
            hasNoLead = false;
            int index = FindMemberIndex(windows, committed, dock.Carrier?.RecordingId);
            if (index < 0)
                return 0.0;
            GhostPlaybackLogic.LoopUnit.MemberWindow win = windows[index];
            double dockUT = Math.Min(dock.UT, win.EndUT);
            if (!FindApproachRun(committed[index], win, dock.StationPid, dock.StationGuid, dockUT,
                    out int first, out int last))
                return 0.0;
            hasNoLead = committed[index].TrackSections[first].startUT <= win.StartUT;
            List<TrajectoryPoint> frames =
                LoopStationAnchor.CollectRunFrames(committed[index].TrackSections, first, last);
            for (int i = frames.Count - 1; i >= 0; i--)
                if (frames[i].ut <= dockUT
                    && new Vector3d(frames[i].latitude, frames[i].longitude, frames[i].altitude).magnitude
                        >= LoopStationAnchor.DockingApproachMeters)
                    return dockUT - frames[i].ut;
            return 0.0;
        }

        /// <summary>How far past the dock the station's first anchor-local frame may sit (the
        /// recorder writes the docked stack's first sample a frame or two after the couple).</summary>
        internal const double StationPoseAfterDockSeconds = 1.0;

        /// <summary>
        /// A re-anchored approach (todo ROUTE-APPROACH-ANCHORED-TO-START-STATION): the carrier's
        /// run of Relative sections on ONE other anchor X (the same anchor recording, or the same
        /// pid where no recording is named) that runs to the dock
        /// (<see cref="LoopStationAnchor.SectionReachesDockToleranceSeconds"/>), walked back like
        /// <see cref="FindApproachRun"/> (gaps up to <see cref="LoopStationAnchor.RunGapToleranceSeconds"/>,
        /// a piece starting at or before the member window's start not added), with the station's
        /// pose in X's frame at the dock: X is the station itself (its own in-tree recording, the
        /// identity), else the first frame on X of the station's docked stack (the dock's merged
        /// child that keeps the station's identity, so its root is the station's) at or after the
        /// dock and within <see cref="StationPoseAfterDockSeconds"/>, else the last frame on X of
        /// the station's own recording that is the dock's other parent, within the same window
        /// before the dock. <paramref name="frames"/> are the run's frames in the station's frame
        /// (<see cref="LoopStationAnchor.ReanchorFrames"/>). False when any part is missing; the
        /// plan then stays timing only. Pure apart from the installed link rule.
        /// </summary>
        internal static bool TryBuildReanchoredRun(
            RecordingTree tree, Recording carrier, GhostPlaybackLogic.LoopUnit.MemberWindow win,
            in StationMeetingCandidate dock, uint stationPid, string stationGuid, double dockUT,
            out int firstSection, out int lastSection, out List<TrajectoryPoint> frames, out string from)
        {
            firstSection = -1;
            lastSection = -1;
            frames = null;
            from = null;
            // A parent-anchored carrier draws its Relative sections body-fixed first and never
            // reaches the engine's re-anchored route: it keeps the timing-only plan.
            if (tree == null || carrier?.TrackSections == null
                || !string.IsNullOrEmpty(carrier.ParentAnchorRecordingId))
                return false;
            List<TrackSection> sections = carrier.TrackSections;
            int last = -1;
            for (int i = 0; i < sections.Count; i++)
            {
                TrackSection sec = sections[i];
                if (!IsAnchoredRelative(sec) || sec.frames == null || sec.frames.Count == 0)
                    continue;
                if (!(sec.startUT < dockUT) || sec.endUT < win.StartUT + WindowEpsilonSeconds)
                    continue;
                if (sec.endUT < dockUT - LoopStationAnchor.SectionReachesDockToleranceSeconds)
                    continue;
                last = i;
            }
            if (last < 0)
                return false;
            int first = last;
            while (first > 0)
            {
                TrackSection prev = sections[first - 1];
                TrackSection cur = sections[first];
                if (!IsAnchoredRelative(prev) || !SameAnchor(prev, sections[last])
                    || prev.endUT < win.StartUT + WindowEpsilonSeconds
                    || prev.startUT <= win.StartUT + WindowEpsilonSeconds
                    || cur.startUT - prev.endUT > LoopStationAnchor.RunGapToleranceSeconds
                    || prev.startUT > cur.startUT)
                    break;
                first--;
            }
            List<TrajectoryPoint> runFrames = LoopStationAnchor.CollectRunFrames(sections, first, last);
            if (runFrames.Count < 2)
                return false;

            TrackSection anchorSec = sections[last];
            Vector3d stationOffset;
            Quaternion stationRotation;
            if (IsStationAnchor(tree, anchorSec, stationPid, stationGuid))
            {
                stationOffset = Vector3d.zero;
                stationRotation = Quaternion.identity;
                from = "station";
            }
            else if (TryFindStationPoseOnAnchor(tree, dock, carrier, anchorSec, stationPid, stationGuid, dockUT,
                         out stationOffset, out stationRotation, out string source))
            {
                from = DescribeAnchor(anchorSec) + " via " + source;
            }
            else
            {
                return false;
            }
            frames = LoopStationAnchor.ReanchorFrames(runFrames, stationOffset, stationRotation);
            firstSection = first;
            lastSection = last;
            return true;
        }

        private static bool IsAnchoredRelative(in TrackSection sec)
            => sec.referenceFrame == ReferenceFrame.Relative
                && (!string.IsNullOrEmpty(sec.anchorRecordingId) || sec.anchorVesselId != 0u);

        /// <summary>True when the two Relative sections are recorded against the same anchor: the
        /// same anchor recording, or (neither naming one) the same anchor pid. Pure.</summary>
        internal static bool SameAnchor(in TrackSection a, in TrackSection b)
        {
            bool aRec = !string.IsNullOrEmpty(a.anchorRecordingId);
            bool bRec = !string.IsNullOrEmpty(b.anchorRecordingId);
            if (aRec || bRec)
                return aRec && bRec && string.Equals(a.anchorRecordingId, b.anchorRecordingId, StringComparison.Ordinal);
            return a.anchorVesselId != 0u && a.anchorVesselId == b.anchorVesselId;
        }

        private static string DescribeAnchor(in TrackSection sec)
            => !string.IsNullOrEmpty(sec.anchorRecordingId)
                ? "recording " + sec.anchorRecordingId
                : "pid " + sec.anchorVesselId.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // True when the anchor of sec IS the station: the in-tree recording it names belongs to
        // the station's launch (a carrier recorded against the station's own recording, a dock
        // whose other parent is that recording).
        private static bool IsStationAnchor(RecordingTree tree, in TrackSection sec, uint stationPid, string stationGuid)
        {
            if (string.IsNullOrEmpty(sec.anchorRecordingId))
                return false;
            if (tree.Recordings == null
                || !tree.TryGetNamed(sec.anchorRecordingId, out Recording anchor))
                return false;
            return IsStationRecording(anchor, stationPid, stationGuid);
        }

        internal static bool IsStationRecording(Recording rec, uint stationPid, string stationGuid)
            => rec != null && rec.VesselPersistentId != 0u
                && MissionPeriodicity.IsSameAnchorIdentity(
                    stationPid, stationGuid, rec.VesselPersistentId, rec.RecordedVesselGuid);

        /// <summary>
        /// The station's pose in the frame of <paramref name="anchorSec"/>'s anchor at the dock:
        /// a frame on the same anchor of a recording that IS the station, nearest the dock: the
        /// docked stack (the dock's merged child, and every other child of the dock branch point
        /// that keeps the station's identity) at or after the dock, else the station's own
        /// recording among the dock's other parents at or before it, each within
        /// <see cref="StationPoseAfterDockSeconds"/>. Pure apart from the installed link rule.
        /// </summary>
        internal static bool TryFindStationPoseOnAnchor(
            RecordingTree tree, in StationMeetingCandidate dock, Recording carrier, in TrackSection anchorSec,
            uint stationPid, string stationGuid, double dockUT,
            out Vector3d stationOffset, out Quaternion stationRotation, out string source)
        {
            stationOffset = Vector3d.zero;
            stationRotation = Quaternion.identity;
            source = null;
            BranchPoint bp = tree != null && tree.BranchPoints != null && !string.IsNullOrEmpty(dock.BranchPointId)
                ? FindBranchPoint(tree, dock.BranchPointId)
                : null;

            var after = new List<Recording>();
            if (IsStationRecording(dock.DockedStack, stationPid, stationGuid))
                after.Add(dock.DockedStack);
            if (bp?.ChildRecordingIds != null && tree.Recordings != null)
                for (int i = 0; i < bp.ChildRecordingIds.Count; i++)
                    if (tree.Recordings.TryGetValue(bp.ChildRecordingIds[i] ?? "", out Recording child)
                        && !after.Contains(child) && IsStationRecording(child, stationPid, stationGuid))
                        after.Add(child);
            for (int i = 0; i < after.Count; i++)
            {
                if (TryFrameOnAnchorNear(after[i], anchorSec, dockUT, true, out TrajectoryPoint p))
                {
                    stationOffset = new Vector3d(p.latitude, p.longitude, p.altitude);
                    stationRotation = p.rotation;
                    source = "docked stack " + after[i].RecordingId;
                    return true;
                }
            }

            if (bp?.ParentRecordingIds != null && tree.Recordings != null)
            {
                for (int i = 0; i < bp.ParentRecordingIds.Count; i++)
                {
                    if (!tree.Recordings.TryGetValue(bp.ParentRecordingIds[i] ?? "", out Recording parent)
                        || parent == null || ReferenceEquals(parent, carrier)
                        || !IsStationRecording(parent, stationPid, stationGuid))
                        continue;
                    if (TryFrameOnAnchorNear(parent, anchorSec, dockUT, false, out TrajectoryPoint p))
                    {
                        stationOffset = new Vector3d(p.latitude, p.longitude, p.altitude);
                        stationRotation = p.rotation;
                        source = "station recording " + parent.RecordingId;
                        return true;
                    }
                }
            }
            return false;
        }

        // The frame of rec on anchorSec's anchor nearest the dock: the first at or after it
        // (afterDock) or the last at or before it, within StationPoseAfterDockSeconds.
        private static bool TryFrameOnAnchorNear(
            Recording rec, in TrackSection anchorSec, double dockUT, bool afterDock, out TrajectoryPoint point)
        {
            point = default;
            if (rec?.TrackSections == null)
                return false;
            bool found = false;
            double best = double.MaxValue;
            for (int s = 0; s < rec.TrackSections.Count; s++)
            {
                TrackSection sec = rec.TrackSections[s];
                if (sec.referenceFrame != ReferenceFrame.Relative || sec.frames == null || !SameAnchor(sec, anchorSec))
                    continue;
                for (int i = 0; i < sec.frames.Count; i++)
                {
                    TrajectoryPoint p = sec.frames[i];
                    double d = afterDock ? p.ut - dockUT : dockUT - p.ut;
                    if (d < -WindowEpsilonSeconds || d > StationPoseAfterDockSeconds)
                        continue;
                    if (d < best)
                    {
                        best = d;
                        point = p;
                        found = true;
                    }
                }
            }
            return found;
        }

        /// <summary>
        /// The first section of the carrier's approach run (<see cref="FindApproachRun"/>), or -1.
        /// Pure apart from the installed link rule.
        /// </summary>
        internal static int FindApproachSection(
            Recording carrier, GhostPlaybackLogic.LoopUnit.MemberWindow win,
            uint stationPid, string stationGuid, double dockUT)
            => FindApproachRun(carrier, win, stationPid, stationGuid, dockUT, out int first, out _) ? first : -1;

        /// <summary>
        /// True when <paramref name="sec"/> is a foreign-anchored Relative section of
        /// <paramref name="carrier"/> anchored to the station: its anchor pid and the guid the
        /// carrier's FOREIGN_ANCHOR rows recorded for it name the same vessel as
        /// (<paramref name="stationPid"/>, <paramref name="stationGuid"/>) by the lock's own
        /// link-aware rule (<see cref="MissionPeriodicity.IsSameAnchorIdentity"/>: the same pid with
        /// guids that do not conclusively differ, or two guids joined by a link row). Pure apart
        /// from the installed link rule.
        /// </summary>
        internal static bool IsStationSection(Recording carrier, in TrackSection sec, uint stationPid, string stationGuid)
        {
            if (carrier == null || !ForeignAnchorSection.IsForeignAnchored(sec, carrier.LoopAnchorVesselId))
                return false;
            string recordedGuid = ForeignAnchorList.FindGuid(carrier.ForeignAnchors, sec.anchorVesselId, sec.startUT);
            return MissionPeriodicity.IsSameAnchorIdentity(stationPid, stationGuid, sec.anchorVesselId, recordedGuid);
        }

        /// <summary>
        /// The members after the dock that would stand beside the live station: the docked stretch
        /// (the dock's children, their later chain pieces, and what is still docked after a kerbal
        /// went out or came back or another ship docked), and every later piece that kept the
        /// station's own identity: its leg between two docks and a later docked stretch it carries.
        /// The ship is drawn again from its undock on, in loops and supply routes alike. The carrier
        /// itself never. Sorted committed indices. Pure apart from the installed link rule.
        /// </summary>
        internal static int[] CollectAfterDockMembers(
            RecordingTree tree, string dockBranchPointId,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, int carrierIndex,
            uint stationPid, string stationGuid = null)
        {
            if (tree?.BranchPoints == null || tree.Recordings == null || string.IsNullOrEmpty(dockBranchPointId))
                return Array.Empty<int>();
            return CollectStationMembers(
                tree, FindBranchPoint(tree, dockBranchPointId)?.ChildRecordingIds, memberWindows, committed,
                carrierIndex, stationPid, stationGuid);
        }

        // The same from the docked recordings themselves.
        private static int[] CollectStationMembers(
            RecordingTree tree, List<string> docked,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, int carrierIndex, uint stationPid, string stationGuid)
        {
            if (docked == null || tree.BranchPoints == null || tree.Recordings == null)
                return Array.Empty<int>();

            var ids = new HashSet<string>(StringComparer.Ordinal);
            // Of them, the pair at the station. The rest is drawn: the ship after its undock, a kerbal outside.
            var paired = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            void Add(string next, bool atStation)
            {
                // Read again when a later parent shows it is the pair: a dock and a boarding have two.
                if (!string.IsNullOrEmpty(next) && (ids.Add(next) | (atStation && paired.Add(next))))
                    queue.Enqueue(next);
            }
            for (int i = 0; i < docked.Count; i++)
                Add(docked[i], true);
            while (queue.Count > 0)
            {
                string id = queue.Dequeue();
                if (!tree.Recordings.TryGetValue(id, out Recording rec) || rec == null)
                    continue;
                bool atStation = paired.Contains(id)
                    || MissionPeriodicity.IsSameAnchorIdentity(stationPid, stationGuid, rec.VesselPersistentId, rec.RecordedVesselGuid);
                if (!string.IsNullOrEmpty(rec.ChainId))
                {
                    foreach (Recording other in tree.Recordings.Values)
                    {
                        if (other != null
                            && string.Equals(other.ChainId, rec.ChainId, StringComparison.Ordinal)
                            && other.ChainBranch == rec.ChainBranch
                            && other.ChainIndex > rec.ChainIndex)
                            Add(other.RecordingId, atStation);
                    }
                }
                if (!string.IsNullOrEmpty(rec.ChildBranchPointId))
                {
                    BranchPoint child = FindBranchPoint(tree, rec.ChildBranchPointId);
                    if (child?.ChildRecordingIds != null)
                        for (int c = 0; c < child.ChildRecordingIds.Count; c++)
                            Add(child.ChildRecordingIds[c], atStation && StaysDocked(tree, rec, child.Type, child.ChildRecordingIds[c]));
                }
            }

            var result = new List<int>();
            foreach (var kv in memberWindows)
            {
                if (kv.Key == carrierIndex || kv.Key < 0 || kv.Key >= committed.Count)
                    continue;
                Recording r = committed[kv.Key];
                if (r == null || r.RecordingId == null || !ids.Contains(r.RecordingId))
                    continue;
                if (paired.Contains(r.RecordingId)
                    || MissionPeriodicity.IsSameAnchorIdentity(stationPid, stationGuid, r.VesselPersistentId, r.RecordedVesselGuid))
                    result.Add(kv.Key);
            }
            result.Sort();
            return result.ToArray();
        }

        // Whether a recording after a branch point of the docked pair `rec` is still that pair: a ship
        // or a kerbal that joined it, or the pair itself beside a kerbal that went out.
        private static bool StaysDocked(RecordingTree tree, Recording rec, BranchPointType type, string childId)
        {
            if (type == BranchPointType.Dock || type == BranchPointType.Board
                || type == BranchPointType.VesselSwitchContinuation)
                return true;
            return type == BranchPointType.EVA && childId != null
                && tree.Recordings.TryGetValue(childId, out Recording next) && next != null
                && MissionPeriodicity.IsSameAnchorIdentity(
                    rec.VesselPersistentId, rec.RecordedVesselGuid, next.VesselPersistentId, next.RecordedVesselGuid);
        }

        internal static BranchPoint FindBranchPoint(RecordingTree tree, string id)
        {
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp != null && string.Equals(bp.Id, id, StringComparison.Ordinal))
                    return bp;
            }
            return null;
        }

        internal static int FindMemberIndex(
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return -1;
            foreach (var kv in memberWindows)
            {
                if (kv.Key < 0 || kv.Key >= committed.Count)
                    continue;
                Recording r = committed[kv.Key];
                if (r != null && string.Equals(r.RecordingId, recordingId, StringComparison.Ordinal))
                    return kv.Key;
            }
            return -1;
        }

        private static string ForeignAnchorName(Recording carrier, uint pid, double sectionStartUT)
        {
            if (carrier?.ForeignAnchors == null)
                return null;
            for (int i = 0; i < carrier.ForeignAnchors.Count; i++)
            {
                ForeignAnchorRecord entry = carrier.ForeignAnchors[i];
                if (entry.Pid == pid)
                    return entry.Name;
            }
            return null;
        }
    }
}
