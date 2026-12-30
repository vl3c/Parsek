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
    // start station (MissionTrip.StartFocus of the trip that times it, TripTiming.Deciding), in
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

        /// <summary>
        /// Reads the start station of <paramref name="trip"/> against the orbit it was on at the
        /// recorded undock.
        /// <see cref="StationLockState.NotEvaluated"/> without a live geometry source or an origin
        /// station; <see cref="StationLockState.NoMeetingPoint"/> (candidate set, not held) when the
        /// tree has no Undock branch point at the recorded undock or the recorded data does not
        /// resolve; <see cref="StationLockState.NotMatched"/> when the live station does not match;
        /// <see cref="StationLockState.NoConstraint"/> when it matches (the reading constrains no
        /// schedule). Reads the live station at most once.
        /// </summary>
        internal static StationLockResult Read(
            MissionTrip trip, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IStationGeometrySource source)
        {
            StationLockResult result = ReadMeeting(trip, tree, windows, source != null ? source.BodyRotationOf : (Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?>)null);
            if (!result.HaveMeeting)
                return result;
            StationLiveOrbit live = source.ReadStationOrbit(result.Candidate.StationPid, result.Candidate.StationGuid);
            StationOrbitMatchResult match = StationOrbitMatch.Classify(result.Meeting, result.Candidate.StationGuid, live);
            result.LiveRead = true;
            result.AsRecorded = live.AsRecorded;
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

        /// <summary>The recorded half of <see cref="Read"/>: where the start station was at the recorded
        /// undock, from the recording alone (<see cref="StationLockResult.HaveMeeting"/>). Pure.</summary>
        internal static StationLockResult ReadMeeting(
            MissionTrip trip, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> bodies)
            => ReadUndock(trip?.StartFocus ?? StationLockFocus.None, tree, windows, bodies);

        /// <summary>How many seconds of its lap the live station of <paramref name="met"/> is ahead of the recording where
        /// the ship leaves it at <paramref name="undockUT"/>. A pushed station goes round in another time than the
        /// recorded one, so over a long stay this is not what it was at the dock; that one where the undock is not told. Pure.</summary>
        internal static double BiasWhenLeft(
            in StationLockResult met, double undockUT, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IStationGeometrySource source)
        {
            double bias = BiasWhenLeft(met.Candidate.StationPid, met.Candidate.StationGuid, undockUT, tree, windows, source);
            return double.IsNaN(bias) ? met.Match.BiasSeconds : bias;
        }

        /// <summary>The same, not a number where the undock is not told. Pure.</summary>
        internal static double BiasWhenLeft(
            uint pid, string guid, double undockUT, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IStationGeometrySource source)
        {
            StationLockResult left = ReadUndock(
                new StationLockFocus { StationPid = pid, StationGuid = guid, DockUT = undockUT }, tree, windows, source.BodyRotationOf);
            double bias = left.HaveMeeting
                ? StationOrbitMatch.Classify(left.Meeting, guid, source.ReadStationOrbit(pid, guid)).BiasSeconds : double.NaN;
            return double.IsInfinity(bias) ? double.NaN : bias;
        }

        // The recorded place of the station the ship leaves at `start`, its undock.
        private static StationLockResult ReadUndock(
            StationLockFocus start, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> bodies)
        {
            var result = new StationLockResult
            {
                State = StationLockState.NotEvaluated,
                LeadSeconds = double.NaN,
                ToleranceSeconds = double.NaN,
                BiasSeconds = double.NaN,
            };
            if (bodies == null || tree == null || !start.IsSet)
                return result;

            uint pid = start.StationPid;
            string guid = start.StationGuid;
            result.HaveCandidate = true;
            result.Candidate = new StationMeetingCandidate
            {
                Origin = StationMeetingOrigin.OriginUndock,
                StationPid = pid,
                StationGuid = guid,
                UT = start.DockUT,
            };

            BranchPoint undock = FindOriginUndock(tree, start.DockUT);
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
                    result.Candidate, tree, windows, bodies, out StationMeetingPoint meeting))
            {
                result.State = StationLockState.NoMeetingPoint;
                result.Reason = "origin undock point unresolved";
                return result;
            }
            result.HaveMeeting = true;
            result.Meeting = meeting;
            return result;
        }

        /// <summary>
        /// Reads the start station again at a round trip's return dock
        /// (<see cref="MissionTrip.ReturnFocus"/>, lock plan 5.4): the recorded dock with it
        /// after the destination, found and read the way the destination's is
        /// (<see cref="StationMeetingDiagnostic.TryFindFocusedStation"/>), against the live
        /// station. <see cref="StationLockState.NotEvaluated"/> when the trip does not come back;
        /// <see cref="StationLockState.NoStation"/> or <see cref="StationLockState.NoMeetingPoint"/>
        /// when the dock or its recorded data does not resolve;
        /// <see cref="StationLockState.NotMatched"/> when the live station does not pass it;
        /// <see cref="StationLockState.NoConstraint"/> when it does (the caller builds the
        /// constraint, <see cref="StationLadder.TryAppendReturnConstraint"/>).
        /// </summary>
        internal static StationLockResult ReadReturn(
            MissionTrip trip, RecordingTree tree,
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
            StationLockFocus back = trip?.ReturnFocus ?? StationLockFocus.None;
            if (source == null || tree == null || !back.IsSet)
                return result;
            return ReadDock(
                back, "return dock point unresolved", tree, timingWindows, committed, source);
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
                    candidate, tree, timingWindows, source.BodyRotationOf, out StationMeetingPoint meeting))
            {
                result.State = StationLockState.NoMeetingPoint;
                result.Reason = unresolved;
                return result;
            }
            result.HaveMeeting = true;
            result.Meeting = meeting;
            StationLiveOrbit live = source.ReadStationOrbit(focus.StationPid, focus.StationGuid);
            result.LiveRead = true;
            result.AsRecorded = live.AsRecorded;
            result.Match = StationOrbitMatch.Classify(meeting, focus.StationGuid, live);
            result.StationName = live.Found ? live.VesselName : null;
            // The approach's own lead only: the dock's tolerance does not read it.
            if (result.Match.Class == StationOrbitClass.Match)
            {
                result.LeadSeconds = StationPhaseLock.ComputeLeadSeconds(
                    timingWindows, committed, dock.StationPid, dock.StationGuid, meeting.BodyName,
                    candidate.UT, result.Match.PeriodSeconds);
                result.FinalSeconds = StationApproachPlanBuilder.ReadFinalSeconds(
                    dock, timingWindows, committed, out result.HasNoLead);
            }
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
