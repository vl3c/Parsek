using System;
using System.Collections.Generic;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // Where the recordings leave a station: its place and speed at the end of what a loop or a route repeats
    // (route-and-loop-rules.md, "When a station counts as moved"). What the recorded flight itself did to the
    // station, a push while docked or a station flown back onto the ship, is part of the flight, so an untouched
    // station is on this orbit and not on the one it had at the dock.
    //
    // Read from the flight's own tree, up to the end of the repeated part or just past the undock, whichever is
    // later: a later Fly adds pieces to the same tree, and those are the player's own pushes. A station without
    // crew or command part gets no piece after the undock; then the last orbit of the docked pair counts, where the
    // undock itself is recorded. Where it is not, the meeting point alone says where the station belongs.
    // Same stored element frame as the meeting point. Pure.
    internal static class StationLeftOrbit
    {
        /// <summary>How long after an undock the station still counts as leaving it: the push of the ports
        /// is over, and no later flight has begun.</summary>
        internal const double UndockSettleSeconds = 60.0;

        private const double EdgeSeconds = 1.0;

        private struct Reading
        {
            internal double UT;
            // Of two readings of one instant: the recording's own last orbit, then a coast, then samples.
            internal int Rank;
            internal Recording Recording;
            internal OrbitSegment Orbit;
            internal TrackSection Section;
        }

        /// <summary>Notes on <paramref name="meeting"/> where the pieces of <paramref name="tree"/> repeated in
        /// <paramref name="windows"/> leave the station. Leaves it as it is when they say nothing.</summary>
        internal static void AddTo(
            ref StationMeetingPoint meeting, in StationMeetingCandidate candidate, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            Func<string, BodyRotation?> bodies)
        {
            if (tree?.Recordings == null || tree.BranchPoints == null || windows == null || bodies == null
                || PartsAtTheMeeting(tree, candidate))
                return;
            double from = meeting.UT, until = double.NegativeInfinity;
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> w in windows)
                until = Math.Max(until, w.Value.EndUT);
            if (!(until >= from))
                return;

            Dictionary<string, double> pair = DockedPair(tree, candidate, from, until);
            foreach (double undockUT in pair.Values)
                until = Math.Max(until, undockUT + UndockSettleSeconds);

            var readings = new List<Reading>();
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec == null || rec.IsDebris)
                    continue;
                double upTo = pair.TryGetValue(rec.RecordingId ?? "", out double undockUT) ? Math.Min(until, undockUT)
                    : MissionPeriodicity.IsSameAnchorIdentity(
                        candidate.StationPid, candidate.StationGuid, rec.VesselPersistentId, rec.RecordedVesselGuid) ? until
                    : double.NegativeInfinity;
                if (rec.StartUT < upTo && rec.EndUT > from)
                    Collect(rec, from, upTo, meeting.BodyName, readings);
            }
            readings.Sort((a, b) => a.UT != b.UT ? b.UT.CompareTo(a.UT) : a.Rank.CompareTo(b.Rank));

            BodyRotation? body = bodies(meeting.BodyName);
            if (!body.HasValue || !TrajectoryMath.BoundaryFrame.IsUsable(body.Value))
                return;
            foreach (Reading r in readings)
            {
                if (!TryState(r, body.Value, out Vector3d place, out Vector3d velocity))
                    continue;
                meeting.HasLeft = true;
                meeting.LeftUT = r.UT;
                meeting.LeftInertial = place;
                meeting.LeftVelocity = velocity;
                meeting.LeftAlone = !pair.ContainsKey(r.Recording.RecordingId);
                return;
            }
        }

        // A flight that begins with an undock meets the station where it leaves it, so the meeting says it all. The
        // vessel named there can be the ship, seen from the station's recording, and it flies on to somewhere else.
        private static bool PartsAtTheMeeting(RecordingTree tree, in StationMeetingCandidate candidate)
        {
            if (candidate.Origin != StationMeetingOrigin.RelativeSection || !string.IsNullOrEmpty(candidate.BranchPointId))
                return false;
            string parent = candidate.Carrier?.ParentBranchPointId;
            double ut = candidate.UT;
            return !string.IsNullOrEmpty(parent) && tree.BranchPoints.Exists(b => b != null && b.Id == parent
                && b.Type == BranchPointType.Undock && Math.Abs(b.UT - ut) <= UndockSettleSeconds);
        }

        // The recordings of the pair docked with the station, from each repeated dock on, with the time of the undock
        // that ends it. A pair whose undock is not recorded is left out: a station without crew or command part gets
        // none, and what follows in the pair's recording is then the ship's own flight home.
        private static Dictionary<string, double> DockedPair(
            RecordingTree tree, in StationMeetingCandidate candidate, double fromUT, double untilUT)
        {
            var pair = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (BranchPoint b in tree.BranchPoints)
            {
                if (b == null || b.Type != BranchPointType.Dock || b.ChildRecordingIds == null
                    || b.UT < fromUT - EdgeSeconds || b.UT > untilUT + EdgeSeconds)
                    continue;
                bool ours = string.Equals(b.Id, candidate.BranchPointId, StringComparison.Ordinal)
                    || (b.TargetVesselPersistentId != 0 && MissionPeriodicity.IsSameAnchorIdentity(
                        candidate.StationPid, candidate.StationGuid, b.TargetVesselPersistentId, b.TargetVesselGuid));
                for (int p = 0; !ours && b.ParentRecordingIds != null && p < b.ParentRecordingIds.Count; p++)
                    ours = tree.Recordings.TryGetValue(b.ParentRecordingIds[p] ?? "", out Recording parent) && parent != null
                        && MissionPeriodicity.IsSameAnchorIdentity(candidate.StationPid, candidate.StationGuid,
                            parent.VesselPersistentId, parent.RecordedVesselGuid);
                if (!ours)
                    continue;
                var pieces = new HashSet<string>(StringComparer.Ordinal);
                double undockUT = FollowToUndock(tree, b, pieces);
                if (!double.IsNaN(undockUT))
                    foreach (string id in pieces)
                        pair[id] = pair.TryGetValue(id, out double known) ? Math.Min(known, undockUT) : undockUT;
            }
            return pair;
        }

        // Goes from a dock through the pieces the docked pair was cut into (chain parts, a kerbal who left or came
        // back, another ship that docked, something that broke off) to its undock. NaN when none is recorded.
        private static double FollowToUndock(RecordingTree tree, BranchPoint dock, HashSet<string> pieces)
        {
            var next = new Queue<string>(dock.ChildRecordingIds);
            double undockUT = double.NaN;
            while (next.Count > 0)
            {
                string id = next.Dequeue();
                if (string.IsNullOrEmpty(id) || !tree.Recordings.TryGetValue(id, out Recording piece) || piece == null || !pieces.Add(id))
                    continue;
                foreach (Recording rec in tree.Recordings.Values)
                    if (rec != null && piece.IsChainRecording && rec.ChainId == piece.ChainId
                        && rec.ChainBranch == piece.ChainBranch && rec.ChainIndex > piece.ChainIndex)
                        next.Enqueue(rec.RecordingId);
                foreach (BranchPoint b in tree.BranchPoints)
                {
                    if (b?.ParentRecordingIds == null || !b.ParentRecordingIds.Contains(id) || b.UT < dock.UT)
                        continue;
                    if (b.Type == BranchPointType.Undock)
                        undockUT = double.IsNaN(undockUT) ? b.UT : Math.Min(undockUT, b.UT);
                    else if (b.ChildRecordingIds != null && (b.Type == BranchPointType.Dock || b.Type == BranchPointType.Board
                        || b.Type == BranchPointType.EVA || b.Type == BranchPointType.JointBreak))
                        foreach (string child in b.ChildRecordingIds)
                            if (tree.Recordings.TryGetValue(child ?? "", out Recording rec) && rec != null && !rec.IsDebris
                                && string.IsNullOrEmpty(rec.EvaCrewName) && (b.Type == BranchPointType.Dock
                                    || b.Type == BranchPointType.Board || rec.VesselPersistentId == piece.VesselPersistentId))
                                next.Enqueue(child);
                }
            }
            return undockUT;
        }

        private static void Collect(Recording rec, double from, double until, string bodyName, List<Reading> into)
        {
            // A recording's last orbit is where it ends, unless it was flown on after the part that counts.
            if (string.Equals(rec.TerminalOrbitBody, bodyName, StringComparison.Ordinal) && rec.EndUT <= until)
                into.Add(new Reading { UT = rec.EndUT, Rank = 0, Recording = rec, Orbit = rec.TerminalOrbitAsSegment() });
            for (int i = 0; rec.OrbitSegments != null && i < rec.OrbitSegments.Count; i++)
            {
                OrbitSegment s = rec.OrbitSegments[i];
                if (!s.isPredicted && string.Equals(s.bodyName, bodyName, StringComparison.Ordinal)
                    && s.startUT < until && s.endUT > from)
                    into.Add(new Reading { UT = Math.Min(s.endUT, until), Rank = 1, Recording = rec, Orbit = s });
            }
            for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
            {
                TrackSection s = rec.TrackSections[i];
                if (s.referenceFrame != ReferenceFrame.OrbitalCheckpoint && s.environment == SegmentEnvironment.ExoBallistic
                    && s.startUT < until && s.endUT > from)
                    into.Add(new Reading { UT = Math.Min(s.endUT, until), Rank = 2, Recording = rec, Section = s });
            }
        }

        private static bool TryState(in Reading r, in BodyRotation body, out Vector3d place, out Vector3d velocity)
        {
            if (r.Rank == 2)
                return StationMeetingPointMath.TryStateAtSectionEnd(r.Section, r.UT, body, out place, out velocity);
            place = velocity = default(Vector3d);
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(r.Orbit, body.GravParameter, out TwoBodyOrbit orbit)
                || !(orbit.Eccentricity < 1.0))
                return false;
            orbit.GetStateAtUT(r.UT, out place, out velocity);
            return !double.IsNaN(place.sqrMagnitude + velocity.sqrMagnitude);
        }
    }
}
