using System;
using System.Collections.Generic;

namespace Parsek
{
    // The origin half of the supply route station hold (owner ruling 2026-12-12, "Pause it too"):
    // a supply route that STARTS docked at an orbital station (a Stop start, or a mid-tree docked
    // origin) runs only while that station is still on the orbit it was on when the recorded flight
    // undocked from it. The meeting point is the recorded undock: the position of the recording
    // that covers the undock instant (the docked stack before it), the velocity of the station's
    // own recording after it (else the docked stack around it), read by the same Missions rule as
    // the destination's dock (StationMeetingPointMath.TryFromDockBranchPoint,
    // StationOrbitMatch.Classify). It is read only for a route's backing mission that names its
    // origin station (Mission.RouteOriginStationPid, set by RouteBackingMission.BuildMission), in
    // every build of that mission's loop unit, beside the destination lock and independent of it
    // (a mission that meets two stations locks none, but each station still gets its reading). It
    // changes no timing: the reading only feeds the Logistics hold (StationLoopCancel keeps it,
    // RouteStationOrbitGate reads it). Nothing is stored.

    internal static class StationOriginLock
    {
        internal const string Tag = StationPhaseLock.Tag;

        /// <summary>How far (s) the tree's Undock branch point may sit from the route's recorded
        /// origin undock UT and still be that undock (a background child starts a physics frame or
        /// two after the UT the route window stamps).</summary>
        internal const double UndockMatchSeconds = 1.0;

        /// <summary>The <see cref="StationLockMemo"/> key of a mission's origin station reading
        /// (the mission id keys its destination station). Pure.</summary>
        internal static string MemoKey(string missionId)
        {
            return (missionId ?? "") + "|origin";
        }

        /// <summary>True when <paramref name="mission"/> names an origin station to read: a route
        /// backing mission with a station pid and a finite undock UT. Pure.</summary>
        internal static bool HasOriginStation(Mission mission)
        {
            return mission != null
                && mission.RouteOriginStationPid != 0
                && !double.IsNaN(mission.RouteOriginUndockUT)
                && !double.IsInfinity(mission.RouteOriginUndockUT)
                && StationLoopCancel.IsRouteBackingMissionId(mission.Id);
        }

        /// <summary>
        /// Reads the mission's origin station against the orbit it was on at the recorded undock.
        /// <see cref="StationLockState.NotEvaluated"/> without a live geometry source or an origin
        /// station; <see cref="StationLockState.NoMeetingPoint"/> (candidate set, not held) when the
        /// tree has no Undock branch point at the recorded undock or the recorded data does not
        /// resolve; <see cref="StationLockState.NotMatched"/> when the live station does not match;
        /// <see cref="StationLockState.NoConstraint"/> when it matches (the reading constrains no
        /// schedule). Reads the live station at most once.
        /// </summary>
        internal static StationLockResult Read(
            Mission mission, RecordingTree tree, IStationGeometrySource source)
        {
            var result = new StationLockResult
            {
                State = StationLockState.NotEvaluated,
                LeadSeconds = double.NaN,
                ToleranceSeconds = double.NaN,
                BiasSeconds = double.NaN,
            };
            if (source == null || tree == null || !HasOriginStation(mission))
                return result;

            uint pid = mission.RouteOriginStationPid;
            string guid = mission.RouteOriginStationGuid;
            result.HaveCandidate = true;
            result.Candidate = new StationMeetingCandidate
            {
                Origin = StationMeetingOrigin.OriginUndock,
                StationPid = pid,
                StationGuid = guid,
                UT = mission.RouteOriginUndockUT,
            };

            BranchPoint undock = FindOriginUndock(tree, mission.RouteOriginUndockUT);
            if (undock == null)
            {
                result.State = StationLockState.NoMeetingPoint;
                result.Reason = "no Undock branch point at the recorded origin undock";
                return result;
            }
            Recording stack = FindParent(tree, undock);
            Recording stationChild = FindStationChild(tree, undock, pid, guid);
            result.Candidate.UT = undock.UT;
            result.Candidate.BranchPointId = undock.Id;
            result.Candidate.Carrier = stack ?? stationChild;
            result.Candidate.DockedStack = stationChild;
            result.Candidate.StationRecording = stack;

            if (result.Candidate.Carrier == null
                || !StationMeetingDiagnostic.TryReadMeetingPoint(
                    result.Candidate, source.BodyRotationOf, out StationMeetingPoint meeting))
            {
                result.State = StationLockState.NoMeetingPoint;
                result.Reason = "origin undock point unresolved";
                return result;
            }
            result.HaveMeeting = true;
            result.Meeting = meeting;

            StationLiveOrbit live = source.ReadStationOrbit(pid, guid);
            StationOrbitMatchResult match = StationOrbitMatch.Classify(meeting, guid, live);
            result.LiveRead = true;
            result.Match = match;
            result.StationName = live.Found ? live.VesselName : null;
            if (match.Class != StationOrbitClass.Match)
            {
                result.State = StationLockState.NotMatched;
                result.Reason = match.Reason;
                return result;
            }
            result.State = StationLockState.NoConstraint;
            result.Reason = "origin station matches; read only (no constraint)";
            return result;
        }

        /// <summary>
        /// Reads the start station again at a round trip's return dock
        /// (<see cref="Mission.RouteReturnDockUT"/>, lock plan 5.4): the recorded dock with it
        /// after the destination, found and read the way the destination's is
        /// (<see cref="StationMeetingDiagnostic.TryFindFocusedStation"/>), against the live
        /// station. <see cref="StationLockState.NotEvaluated"/> when the route does not come back;
        /// <see cref="StationLockState.NoStation"/> or <see cref="StationLockState.NoMeetingPoint"/>
        /// when the dock or its recorded data does not resolve;
        /// <see cref="StationLockState.NotMatched"/> when the live station does not pass it;
        /// <see cref="StationLockState.NoConstraint"/> when it does (the caller builds the
        /// constraint, <see cref="StationLadder.TryAppendReturnConstraint"/>).
        /// </summary>
        internal static StationLockResult ReadReturn(
            Mission mission, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> timingWindows,
            IReadOnlyList<Recording> committed, IStationGeometrySource source)
        {
            var result = new StationLockResult
            {
                State = StationLockState.NotEvaluated,
                LeadSeconds = double.NaN,
                ToleranceSeconds = double.NaN,
                BiasSeconds = double.NaN,
            };
            if (source == null || tree == null || !HasOriginStation(mission)
                || double.IsNaN(mission.RouteReturnDockUT) || double.IsInfinity(mission.RouteReturnDockUT))
                return result;
            return ReadDock(
                new StationLockFocus
                {
                    StationPid = mission.RouteOriginStationPid,
                    StationGuid = mission.RouteOriginStationGuid,
                    DockUT = mission.RouteReturnDockUT,
                },
                "return dock point unresolved", tree, timingWindows, committed, source);
        }

        /// <summary>The one live reading of a station at a recorded dock after the destination's:
        /// the return dock (<see cref="ReadReturn"/>) or the next station's
        /// (<see cref="StationNextLock.Read"/>). It constrains nothing itself.</summary>
        internal static StationLockResult ReadDock(
            in StationLockFocus focus, string unresolved, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> timingWindows,
            IReadOnlyList<Recording> committed, IStationGeometrySource source)
        {
            var result = new StationLockResult
            {
                State = StationLockState.NotEvaluated,
                LeadSeconds = double.NaN,
                ToleranceSeconds = double.NaN,
                BiasSeconds = double.NaN,
            };
            if (!StationMeetingDiagnostic.TryFindFocusedStation(
                    tree, timingWindows, committed, focus, out StationMeetingCandidate candidate,
                    out StationMeetingCandidate dock, out _, out string notFound))
            {
                result.State = StationLockState.NoStation;
                result.Reason = notFound;
                return result;
            }
            result.HaveCandidate = true;
            result.Candidate = candidate;
            result.HaveDock = true;
            result.Dock = dock;
            if (!StationMeetingDiagnostic.TryReadMeetingPoint(
                    candidate, source.BodyRotationOf, out StationMeetingPoint meeting))
            {
                result.State = StationLockState.NoMeetingPoint;
                result.Reason = unresolved;
                return result;
            }
            result.HaveMeeting = true;
            result.Meeting = meeting;
            StationLiveOrbit live = source.ReadStationOrbit(focus.StationPid, focus.StationGuid);
            result.LiveRead = true;
            result.Match = StationOrbitMatch.Classify(meeting, focus.StationGuid, live);
            result.StationName = live.Found ? live.VesselName : null;
            // The approach's own lead only: the dock's tolerance does not read it.
            if (result.Match.Class == StationOrbitClass.Match)
                result.LeadSeconds = StationPhaseLock.ComputeLeadSeconds(
                    timingWindows, committed, dock.StationPid, dock.StationGuid, meeting.BodyName,
                    candidate.UT, result.Match.PeriodSeconds);
            result.State = result.Match.Class == StationOrbitClass.Match
                ? StationLockState.NoConstraint : StationLockState.NotMatched;
            result.Reason = result.Match.Reason;
            return result;
        }

        /// <summary>The Undock branch point nearest <paramref name="undockUT"/> within
        /// <see cref="UndockMatchSeconds"/>, or null. Ties keep the first. Pure.</summary>
        internal static BranchPoint FindOriginUndock(RecordingTree tree, double undockUT)
        {
            if (tree?.BranchPoints == null || double.IsNaN(undockUT) || double.IsInfinity(undockUT))
                return null;
            BranchPoint best = null;
            double bestDelta = double.PositiveInfinity;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp == null || bp.Type != BranchPointType.Undock)
                    continue;
                double delta = Math.Abs(bp.UT - undockUT);
                if (delta <= UndockMatchSeconds && delta < bestDelta)
                {
                    bestDelta = delta;
                    best = bp;
                }
            }
            return best;
        }

        // The docked stack the undock split: the branch point's single parent recording.
        private static Recording FindParent(RecordingTree tree, BranchPoint bp)
        {
            if (bp.ParentRecordingIds == null || bp.ParentRecordingIds.Count != 1 || tree.Recordings == null
                || string.IsNullOrEmpty(bp.ParentRecordingIds[0]))
                return null;
            return tree.Recordings.TryGetValue(bp.ParentRecordingIds[0], out Recording rec) ? rec : null;
        }

        // The undock child that is the station (the extraction's anchor identity rule: the same pid
        // with a guid that does not conclusively differ, or a guid linked to it); null when none.
        private static Recording FindStationChild(RecordingTree tree, BranchPoint bp, uint pid, string guid)
        {
            if (bp.ChildRecordingIds == null || tree.Recordings == null)
                return null;
            for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
            {
                string id = bp.ChildRecordingIds[c];
                if (string.IsNullOrEmpty(id) || !tree.Recordings.TryGetValue(id, out Recording rec)
                    || rec == null || rec.IsDebris)
                    continue;
                if (MissionPeriodicity.IsSameAnchorIdentity(pid, guid, rec.VesselPersistentId, rec.RecordedVesselGuid))
                    return rec;
            }
            return null;
        }
    }
}
