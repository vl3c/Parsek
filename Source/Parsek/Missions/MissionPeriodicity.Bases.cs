using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The vessels a flight meets on the ground: a base turns with its body, so meeting it asks for nothing
    // beyond the ground it stands on, which the body's own rotation constraint already times.
    internal static partial class MissionPeriodicity
    {
        // Slower over the ground than this, over at least the span below, a vessel stands. Float rotations
        // in the samples move a parked base by centimetres, and no low orbit is within ten times of it.
        private const double StandingMetersPerSecond = 1.0;
        private const double StandingMinSeconds = 1.0;
        // A row's first and last section lie up to a sample inside its ends (0.1 s on the recorded rovers).
        private const double NearestSectionSeconds = 1.0;

        // One met vessel: the entries that name it and what its meetings show.
        private sealed class MetVessel
        {
            public uint Pid;
            public string Guid;
            public readonly List<string> Keys = new List<string>();
            public readonly List<TrackSection> InSpace = new List<TrackSection>();
            public readonly List<Recording> Owners = new List<Recording>();
            public bool OnGround;
            public bool OwnerIsStation;
        }

        /// <summary>
        /// Takes every vessel that the flight met standing on the ground out of <paramref name="anchors"/>
        /// and returns how many vessels it took, their entries in <paramref name="taken"/>. The recordings alone decide, so a base that was moved,
        /// recovered or destroyed since changes no launch time: a vessel is a base when a meeting with it
        /// happened on the ground (either side landed, or docked into or undocked from a stack that stood
        /// there), or when it stood still under a ship flying low. A vessel also met in space is a station
        /// and stays, unless it stood still over the ground there too. An entry whose vessel cannot be named
        /// stays, so the classifier refuses it as before. Pure apart from the installed link rule.
        /// </summary>
        internal static int LeaveOutBases(
            Dictionary<string, VesselAnchorInfo> anchors,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            uint selfPid, string selfGuid,
            IReadOnlyList<Recording> committed, IBodyInfo bodyInfo, string missionTag, out List<string> taken,
            OwnShips ownShips = null)
        {
            taken = new List<string>();
            if (anchors == null || anchors.Count == 0 || memberWindows == null || committed == null)
                return 0;
            var met = new List<MetVessel>();
            foreach (var kv in anchors)
            {
                if (ResolveAnchorCandidate(kv.Value, selfPid, selfGuid, ownShips, committed,
                        out uint pid, out string guid, out _, out _) != AnchorCandidateOutcome.Resolved)
                    continue;
                MetVessel vessel = met.Find(m => IsSameAnchorIdentity(m.Pid, m.Guid, pid, guid));
                if (vessel == null)
                    met.Add(vessel = new MetVessel { Pid = pid, Guid = guid });
                vessel.Keys.Add(kv.Key);
                ReadMeetings(vessel, kv.Value, memberWindows, committed, bodyInfo);
            }

            var basePids = new List<string>();
            for (int i = 0; i < met.Count; i++)
            {
                MetVessel vessel = met[i];
                bool stood = vessel.OnGround || DockedOnGround(vessel, committed);
                if (!stood || vessel.InSpace.Exists(s => !StoodStill(s, vessel.OwnerIsStation, bodyInfo)))
                    continue;
                for (int k = 0; k < vessel.Keys.Count; k++)
                    anchors.Remove(vessel.Keys[k]);
                taken.AddRange(vessel.Keys);
                basePids.Add(vessel.Pid.ToString(CultureInfo.InvariantCulture));
            }
            if (basePids.Count > 0 && !SuppressLogging)
                ParsekLog.Verbose("MissionPeriodicity",
                    $"ExtractConstraints: {missionTag} met on the ground, no constraint: pid={string.Join(",", basePids)}");
            return basePids.Count;
        }

        // The sections behind one entry, each a meeting on the ground, low over it or in space.
        private static void ReadMeetings(
            MetVessel vessel, in VesselAnchorInfo entry,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IBodyInfo bodyInfo)
        {
            foreach (var kv in memberWindows)
            {
                Recording owner = kv.Key >= 0 && kv.Key < committed.Count ? committed[kv.Key] : null;
                if (owner?.TrackSections == null
                    || !string.Equals(owner.RecordingId, entry.OwnerRecordingId, StringComparison.Ordinal))
                    continue;
                bool ownerIsStation = IsSameAnchorIdentity(
                    vessel.Pid, vessel.Guid, owner.VesselPersistentId, owner.RecordedVesselGuid);
                vessel.OwnerIsStation |= ownerIsStation;
                vessel.Owners.Add(owner);
                for (int i = 0; i < owner.TrackSections.Count; i++)
                {
                    TrackSection sec = owner.TrackSections[i];
                    if (sec.referenceFrame != ReferenceFrame.Relative
                        || sec.anchorVesselId != entry.SectionPid
                        || (entry.SectionPid == 0 && !string.Equals(
                            sec.anchorRecordingId, entry.AnchorRecordingId, StringComparison.Ordinal))
                        || Math.Min(sec.endUT, kv.Value.EndUT) <= Math.Max(sec.startUT, kv.Value.StartUT))
                        continue;
                    if (EnvironmentDetector.IsSurfaceEnvironment(sec.environment))
                        vessel.OnGround = true;
                    else if (!IsRotationConstrainingEnvironment(sec.environment))
                        vessel.InSpace.Add(sec);
                    else if (!vessel.OnGround)
                        vessel.OnGround = StoodStill(sec, ownerIsStation, bodyInfo)
                            || StandsAt(FindCommittedRecordingById(committed, sec.anchorRecordingId), sec.endUT);
                }
            }
        }

        // Two ships that undock on the ground push each other up and count as flying until they stand again
        // (stock Vessel.updateSituation), so for that second neither of them is landed: the docked stack was.
        // The same goes for a ship that comes straight down into a port.
        private static bool DockedOnGround(MetVessel vessel, IReadOnlyList<Recording> committed)
        {
            for (int o = 0; o < vessel.Owners.Count; o++)
                if (StoodDockedAt(vessel, vessel.Owners[o].ChildBranchPointId, committed)
                    || StoodDockedAt(vessel, vessel.Owners[o].ParentBranchPointId, committed))
                    return true;
            return false;
        }

        // The dock or undock at one branch point: the stack before or after it stood, and the vessel was part of
        // it. A ship can leave a base and then meet another vessel in the same recording.
        private static bool StoodDockedAt(MetVessel vessel, string branchPointId, IReadOnlyList<Recording> committed)
        {
            if (string.IsNullOrEmpty(branchPointId))
                return false;
            bool stood = false, partOfIt = false;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording r = committed[i];
                bool after = r?.ParentBranchPointId == branchPointId, before = r?.ChildBranchPointId == branchPointId;
                if (r == null || r.IsDebris || !(after || before))
                    continue;
                stood |= StandsAt(r, after ? r.StartUT : r.EndUT);
                partOfIt |= IsSameAnchorIdentity(vessel.Pid, vessel.Guid, r.VesselPersistentId, r.RecordedVesselGuid);
            }
            return stood && partOfIt;
        }

        /// <summary>True when the dock or undock at a branch point happened on the ground: one of the vessels before or
        /// after it stood there. Pure.</summary>
        internal static bool HappensOnTheGround(string branchPointId, IReadOnlyList<Recording> committed)
        {
            for (int i = 0; !string.IsNullOrEmpty(branchPointId) && committed != null && i < committed.Count; i++)
            {
                Recording r = committed[i];
                if (r != null && !r.IsDebris
                    && ((r.ParentBranchPointId == branchPointId && StandsAt(r, r.StartUT))
                        || (r.ChildBranchPointId == branchPointId && StandsAt(r, r.EndUT))))
                    return true;
            }
            return false;
        }

        /// <summary>True when <paramref name="rec"/> is on the ground at <paramref name="ut"/>: its section
        /// there is landed. Where it has none, it began or ended the recording landed on that side, or the
        /// nearest section within <see cref="NearestSectionSeconds"/> is landed. Pure.</summary>
        internal static bool StandsAt(Recording rec, double ut)
        {
            if (rec == null)
                return false;
            double nearest = NearestSectionSeconds;
            bool stoodNearby = false;
            for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
            {
                TrackSection sec = rec.TrackSections[i];
                bool stood = EnvironmentDetector.IsSurfaceEnvironment(sec.environment);
                if (sec.startUT <= ut && ut <= sec.endUT)
                    return stood;
                double away = ut < sec.startUT ? sec.startUT - ut : ut - sec.endUT;
                if (away <= nearest)
                {
                    nearest = away;
                    stoodNearby = stood;
                }
            }
            if (ut <= rec.StartUT && !string.IsNullOrEmpty(rec.StartSituation))
                return rec.StartSituation == "Landed" || rec.StartSituation == "Splashed" || rec.StartSituation == "Prelaunch";
            if (ut >= rec.EndUT && rec.TerminalStateValue.HasValue)
                return rec.TerminalStateValue == TerminalState.Landed || rec.TerminalStateValue == TerminalState.Splashed;
            return stoodNearby;
        }

        /// <summary>
        /// True when the vessel of a Relative section kept its place over the ground from its first
        /// to its last paired sample. False when that cannot be read (one surface missing, too short). Pure.
        /// </summary>
        internal static bool StoodStill(in TrackSection sec, bool ownerIsStation, IBodyInfo bodyInfo)
        {
            List<TrajectoryPoint> shadow = sec.bodyFixedFrames, local = sec.frames;
            if (bodyInfo == null || shadow == null || shadow.Count < 2 || (!ownerIsStation && (local == null || local.Count < 2)))
                return false;
            TrajectoryPoint first = shadow[0], last = shadow[shadow.Count - 1];
            double seconds = last.ut - first.ut;
            if (!(seconds >= StandingMinSeconds) || !string.Equals(first.bodyName, last.bodyName, StringComparison.Ordinal))
                return false;
            double radius = bodyInfo.Radius(first.bodyName);
            return TryPlaceOf(first, local, 0, ownerIsStation, radius, out Vector3d a)
                && TryPlaceOf(last, local, (local?.Count ?? 0) - 1, ownerIsStation, radius, out Vector3d b)
                && (b - a).magnitude <= StandingMetersPerSecond * seconds;
        }

        // The recorder writes both surfaces of a sample together, so the ends of the two lists pair up.
        private static bool TryPlaceOf(
            in TrajectoryPoint shadow, List<TrajectoryPoint> local, int at, bool ownerIsStation, double radius, out Vector3d place)
        {
            if (ownerIsStation)
            {
                place = StationMeetingPointMath.BodyLocalPosition(shadow.latitude, shadow.longitude, shadow.altitude, radius);
                return !double.IsNaN(place.magnitude);
            }
            place = default(Vector3d);
            return Math.Abs(local[at].ut - shadow.ut) <= 1e-6
                && StationMeetingPointMath.TryStationBodyLocalFromRelativePair(shadow, local[at], radius, out place);
        }
    }
}
