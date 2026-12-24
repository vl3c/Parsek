using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The vessels a mission is recorded beside that stand on the ground. The recorder writes a ship that comes within
    // a few hundred metres of a landed base relative to it, so the base reads as a vessel to meet. A base turns with
    // its body: it asks for the ground it stands on and nothing else.
    internal static partial class MissionPeriodicity
    {
        // A vessel at rest on the ground, or adrift on the water, moves less than this over it (m/s). One of the two samples
        // may be a physics frame off its UT, which a ship closing at 100 m/s turns into 2 m.
        private const double StandingSpeedMetersPerSecond = 5.0;
        // The shortest stretch a standstill is read from (s). The recorder writes about 1 s beside the base after an undock.
        private const double StandingSpanSeconds = 0.5;

        /// <summary>
        /// Takes out of <paramref name="anchors"/> every vessel that stood on the ground at each recorded meeting with it
        /// and has no orbit to wait for today, and gives the earliest such meeting per body in
        /// <paramref name="groundByBody"/>. The ship flies to the recorded place whether the base stands there, was moved or is gone.
        /// A vessel met once in orbit, one that orbits now and one whose identity does not resolve stay in and are judged as
        /// stations. Returns how many vessels were taken out. Pure apart from the live lookup and the installed link rule.
        /// </summary>
        internal static int TakeOutGroundAnchors(
            Dictionary<string, VesselAnchorInfo> anchors, uint selfPid, string selfGuid,
            IBodyInfo bodyInfo, IReadOnlyList<Recording> committed, Dictionary<string, double> groundByBody)
        {
            var met = new List<GroundAnchorVessel>();
            foreach (var kv in anchors)
            {
                if (ResolveAnchorCandidate(kv.Value, selfPid, selfGuid, committed,
                        out uint pid, out string guid, out string recordingId, out _) != AnchorCandidateOutcome.Resolved)
                    continue;
                GroundAnchorVessel vessel = met.Find(v => IsSameAnchorIdentity(v.Pid, v.Guid, pid, guid));
                if (vessel == null)
                    met.Add(vessel = new GroundAnchorVessel { Pid = pid, Guid = guid });
                vessel.Keys.Add(kv.Key);
                bool ownerIsAnchor = string.Equals(recordingId, kv.Value.OwnerRecordingId, StringComparison.Ordinal);
                foreach (TrackSection section in kv.Value.Sections ?? new List<TrackSection>())
                    vessel.Add(StandsOnTheGround(section, ownerIsAnchor, bodyInfo, out string body), body, kv.Value.EarliestUT);
            }

            int taken = 0;
            foreach (GroundAnchorVessel vessel in met)
            {
                if (vessel.Body == null || vessel.Moved || bodyInfo.TryGetVesselOrbit(vessel.Pid, vessel.Guid, out _, out _))
                    continue;
                taken++;
                foreach (string key in vessel.Keys)
                    anchors.Remove(key);
                if (!groundByBody.TryGetValue(vessel.Body, out double earliest) || vessel.UT < earliest)
                    groundByBody[vessel.Body] = vessel.UT;
                if (!SuppressLogging)
                    ParsekLog.VerboseRateLimited("MissionPeriodicity",
                        "ground-anchor." + vessel.Pid.ToString(CultureInfo.InvariantCulture),
                        $"ExtractConstraints: vessel pid={vessel.Pid.ToString(CultureInfo.InvariantCulture)} stood on the ground of " +
                        $"{vessel.Body} when the ship met it at ut={vessel.UT.ToString("F1", CultureInfo.InvariantCulture)}: " +
                        "it asks for that ground, not for an orbit");
            }
            return taken;
        }

        private sealed class GroundAnchorVessel
        {
            public uint Pid;
            public string Guid;
            public readonly List<string> Keys = new List<string>();
            public string Body;
            public double UT = double.PositiveInfinity;
            public bool Moved;

            public void Add(bool? stands, string body, double ut)
            {
                if (stands == false || (stands == true && Body != null && !string.Equals(Body, body, StringComparison.Ordinal)))
                    Moved = true;
                if (stands != true)
                    return;
                Body = body;
                UT = Math.Min(UT, ut);
            }
        }

        /// <summary>
        /// Whether the vessel a Relative section is anchored to (or, with <paramref name="ownerIsAnchor"/>, the one it was
        /// recorded on) stood on the ground: from its first sample to its last it kept its place over
        /// <paramref name="body"/>, and there that is no orbit, since an orbit with so little speed would dip below the
        /// surface. A station in synchronous orbit keeps its place too and fails the second half. Null when the section has no
        /// two such places half a second apart. Pure.
        /// </summary>
        internal static bool? StandsOnTheGround(TrackSection section, bool ownerIsAnchor, IBodyInfo bodyInfo, out string body)
        {
            body = null;
            List<TrajectoryPoint> own = section.bodyFixedFrames;
            if (own == null || own.Count < 2 || bodyInfo == null)
                return null;
            body = own[0].bodyName;
            double radius = bodyInfo.Radius(body), mu = bodyInfo.GravParameter(body), day = bodyInfo.RotationPeriod(body);
            if (!(radius > 0.0) || !(mu > 0.0) || double.IsNaN(day))
                return null;

            int i = 0, k = own.Count - 1;
            Vector3d first = default(Vector3d), last = default(Vector3d);
            while (i < k && !At(section, i, ownerIsAnchor, body, radius, out first))
                i++;
            while (k > i && !At(section, k, ownerIsAnchor, body, radius, out last))
                k--;
            if (k <= i)
                return null;
            // Halfway too: a station is back over nearly the same place after a lap.
            if (Left(first, own[i].ut, last, own[k].ut)
                || (At(section, (i + k) / 2, ownerIsAnchor, body, radius, out Vector3d middle)
                    && Left(first, own[i].ut, middle, own[(i + k) / 2].ut)))
                return false;
            if (own[k].ut - own[i].ut < StandingSpanSeconds)
                return null;
            double r = last.magnitude;
            double turn = day == 0.0 || double.IsInfinity(day) ? 0.0 : 2.0 * Math.PI / day;
            // At rest over the ground the speed is all sideways, so this is the far end of the orbit with that speed, and q is its
            // speed squared over that of a circle there: the near end lies at r q / (2 - q).
            double q = turn * turn * (last.x * last.x + last.z * last.z) * r / mu;
            return q < 1.0 && r * q / (2.0 - q) < radius;
        }

        /// <summary>
        /// The body on whose ground a recording ends by docking, or null: its last section is on the ground, or it is
        /// recorded beside a vessel that stands there (<see cref="StandsOnTheGround"/>), which a ship that comes down
        /// on a port of the base is until it docks. A line that ends here ends on the ground, like a landing. Pure.
        /// </summary>
        internal static string DockedOnTheGroundOf(Recording rec, IBodyInfo bodyInfo)
        {
            if (rec == null || rec.TerminalStateValue != TerminalState.Docked || rec.TrackSections == null || rec.TrackSections.Count == 0)
                return null;
            TrackSection last = rec.TrackSections[0];
            foreach (TrackSection section in rec.TrackSections)
                if (section.endUT >= last.endUT)
                    last = section;
            if (last.environment == SegmentEnvironment.SurfaceMobile || last.environment == SegmentEnvironment.SurfaceStationary)
                return ResolveSectionBody(rec, last);
            return last.referenceFrame == ReferenceFrame.Relative && StandsOnTheGround(last, false, bodyInfo, out string body) == true
                ? body : null;
        }

        private static bool At(TrackSection section, int sample, bool ownerIsAnchor, string body, double radius, out Vector3d at)
        {
            at = default(Vector3d);
            TrajectoryPoint own = section.bodyFixedFrames[sample];
            return string.Equals(own.bodyName, body, StringComparison.Ordinal)
                && StationMeetingPointMath.TryStationBodyLocalAtShadowSample(own, section.frames, ownerIsAnchor, radius, out at);
        }

        private static bool Left(Vector3d from, double fromUT, Vector3d to, double toUT)
            => (to - from).magnitude > StandingSpeedMetersPerSecond * Math.Max(1.0, toUT - fromUT);
    }
}
