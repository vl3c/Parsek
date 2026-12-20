using System;
using System.Collections.Generic;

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
        /// member window, or the docking member has no lead stretch. A supply route's lock names
        /// its destination dock (<see cref="StationLockResult.Dock"/>, lock plan gap 9): the plan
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
            reason = null;
            if (stationLock.State != StationLockState.Locked || !stationLock.HaveCandidate)
            {
                reason = "station not locked (" + stationLock.State.ToString() + ")";
                return null;
            }
            if (schedule == null || !schedule.IsStationLocked)
            {
                reason = "no station-locked schedule";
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
            }
            if (!haveDock)
            {
                reason = "no Dock branch point with station pid="
                    + candidate.StationPid.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " in a member window";
                return null;
            }

            int carrierIndex = FindMemberIndex(memberWindows, committed, dock.Carrier?.RecordingId);
            if (carrierIndex < 0)
            {
                reason = "the docking recording is not a member";
                return null;
            }
            Recording carrier = committed[carrierIndex];
            GhostPlaybackLogic.LoopUnit.MemberWindow win = memberWindows[carrierIndex];
            double dockUT = Math.Min(dock.UT, win.EndUT);
            string stationGuid = !string.IsNullOrEmpty(candidate.StationGuid)
                ? candidate.StationGuid
                : dock.StationGuid;

            var plan = new LoopStationApproachPlan
            {
                StationPid = candidate.StationPid,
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
            else
            {
                plan.Mode = StationApproachMode.TimingOnly;
                plan.MeetingUT = dockUT;
            }

            double lead = stationLock.LeadSeconds;
            double rampStart = !double.IsNaN(lead) && !double.IsInfinity(lead) && lead > 0.0
                ? plan.MeetingUT - lead
                : win.StartUT;
            plan.RampStartUT = Math.Max(rampStart, win.StartUT);
            if (!(plan.MeetingUT - plan.RampStartUT > 0.0))
            {
                reason = "no lead stretch before the meeting instant";
                return null;
            }

            plan.HiddenAfterDockMembers = CollectAfterDockMembers(
                tree, dock.BranchPointId, memberWindows, committed, carrierIndex);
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
        /// The members that descend from the dock: the dock's children, every later chain piece of
        /// each, and the children of each one's own branch point, transitively; the carrier itself
        /// never. Sorted committed indices. Pure.
        /// </summary>
        internal static int[] CollectAfterDockMembers(
            RecordingTree tree, string dockBranchPointId,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, int carrierIndex)
        {
            if (tree?.BranchPoints == null || tree.Recordings == null || string.IsNullOrEmpty(dockBranchPointId))
                return Array.Empty<int>();
            BranchPoint dockBp = FindBranchPoint(tree, dockBranchPointId);
            if (dockBp?.ChildRecordingIds == null)
                return Array.Empty<int>();

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            for (int i = 0; i < dockBp.ChildRecordingIds.Count; i++)
                queue.Enqueue(dockBp.ChildRecordingIds[i]);
            while (queue.Count > 0)
            {
                string id = queue.Dequeue();
                if (string.IsNullOrEmpty(id) || !ids.Add(id))
                    continue;
                if (!tree.Recordings.TryGetValue(id, out Recording rec) || rec == null)
                    continue;
                if (!string.IsNullOrEmpty(rec.ChainId))
                {
                    foreach (Recording other in tree.Recordings.Values)
                    {
                        if (other != null
                            && string.Equals(other.ChainId, rec.ChainId, StringComparison.Ordinal)
                            && other.ChainBranch == rec.ChainBranch
                            && other.ChainIndex > rec.ChainIndex)
                            queue.Enqueue(other.RecordingId);
                    }
                }
                if (!string.IsNullOrEmpty(rec.ChildBranchPointId))
                {
                    BranchPoint child = FindBranchPoint(tree, rec.ChildBranchPointId);
                    if (child?.ChildRecordingIds != null)
                        for (int c = 0; c < child.ChildRecordingIds.Count; c++)
                            queue.Enqueue(child.ChildRecordingIds[c]);
                }
            }

            var result = new List<int>();
            foreach (var kv in memberWindows)
            {
                if (kv.Key == carrierIndex || kv.Key < 0 || kv.Key >= committed.Count)
                    continue;
                Recording r = committed[kv.Key];
                if (r != null && r.RecordingId != null && ids.Contains(r.RecordingId))
                    result.Add(kv.Key);
            }
            result.Sort();
            return result.ToArray();
        }

        private static BranchPoint FindBranchPoint(RecordingTree tree, string id)
        {
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp != null && string.Equals(bp.Id, id, StringComparison.Ordinal))
                    return bp;
            }
            return null;
        }

        private static int FindMemberIndex(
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
