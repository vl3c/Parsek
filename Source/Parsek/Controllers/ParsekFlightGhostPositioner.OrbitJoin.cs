using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The orbit of a ghost, drawn joined to the points recorded before and after it (OrbitPointJoin).
    internal sealed partial class ParsekFlightGhostPositioner
    {
        private sealed class OrbitJoinEntry
        {
            internal OrbitJoinRequest Request;
            internal object Sections, NextSections;
            internal bool PastItsEnd;
            internal double LastFlownUT;
            internal OrbitSegment Segment;
            internal OrbitPointJoin Join;
            // The Re-Fly anchor map the join was made beside.
            internal string AnchorSession;
            internal int AnchorCount;
        }

        // By the orbit cache's key, and gone with it (ClearOrbitPlaybackCaches). A row of a loop is a view made anew
        // over the same sections, so those tell the recording, not the object.
        private readonly Dictionary<long, OrbitJoinEntry> orbitJoins = new Dictionary<long, OrbitJoinEntry>();

        /// <summary>The bodies the joins are read on. A test host has no live ones and gives its own.</summary>
        internal Func<string, UnrecordedCoastBridge.BridgeBody?> OrbitJoinBodies = CoastBridgePlayback.LiveBodies;

        private static OrbitJoinRequest OrbitJoinOf(IPlaybackTrajectory traj)
            => new OrbitJoinRequest { Rec = traj as IOrbitsJoinPoints };

        /// <summary>
        /// What to add to the unturned place <paramref name="world"/> of <paramref name="orbit"/> at
        /// <paramref name="drawUT"/>, a world vector; zero for an aimed-again launch of
        /// the own loops (it flies other orbits than its points) and where nothing is joined.
        /// <paramref name="ut"/> is the recorded UT, <paramref name="drawUT"/> the one the orbit is read at.
        /// </summary>
        private Vector3d OrbitJoinOffset(OrbitJoinRequest request, OrbitSegment segment, long cacheKey, Orbit orbit,
            CelestialBody body, Vector3d world, double ut, double drawUT)
        {
            if (request.Rec == null || !TryGetOrbitJoin(request, segment, cacheKey, out OrbitPointJoin join) || !join.Active)
                return Vector3d.zero;
            Vector3d offset = OrbitPointJoin.ToFrame(
                join.OffsetAt(ut), (world - body.position).xzy, orbit.getOrbitalVelocityAtUT(drawUT)).xzy;
            return ParsekFlight.IsFiniteVector3d(offset) ? offset : Vector3d.zero;
        }

        private bool TryGetOrbitJoin(OrbitJoinRequest request, OrbitSegment segment, long cacheKey, out OrbitPointJoin join)
        {
            string anchorSession = Rendering.RenderSessionState.CurrentSessionId;
            int anchorCount = Rendering.RenderSessionState.Count;
            bool pastItsEnd = request.Rec.IsPastItsEnd(segment);
            double lastFlownUT = request.Rec.LastFlownUT;
            if (orbitJoins.TryGetValue(cacheKey, out OrbitJoinEntry entry)
                && entry.AnchorCount == anchorCount && string.Equals(entry.AnchorSession, anchorSession, StringComparison.Ordinal)
                && entry.Request.PastEnd == request.PastEnd
                && entry.PastItsEnd == pastItsEnd && entry.LastFlownUT == lastFlownUT
                && ReferenceEquals(entry.Request.Next, request.Next)
                && ReferenceEquals(entry.Sections, request.Rec.TrackSections)
                && ReferenceEquals(entry.NextSections, request.Next?.TrackSections)
                && entry.Segment.startUT == segment.startUT && entry.Segment.endUT == segment.endUT && entry.Segment.epoch == segment.epoch
                && entry.Segment.semiMajorAxis == segment.semiMajorAxis
                && entry.Segment.meanAnomalyAtEpoch == segment.meanAnomalyAtEpoch
                && entry.Segment.longitudeOfAscendingNode == segment.longitudeOfAscendingNode)
            {
                join = entry.Join;
                return true;
            }
            request.PointsMoved = anchorCount > 0 && Rendering.RenderSessionState.HasAnchors(request.Rec.RecordingId);
            if (!OrbitPointJoin.TryBuild(segment, request, OrbitJoinBodies, out join))
            {
                ParsekLog.VerboseRateLimited("Playback", "orbit-join-no-body|" + (segment.bodyName ?? "(none)"),
                    "Orbit not joined to its points yet: body " + (segment.bodyName ?? "(none)") + " not known", 30.0);
                return false;
            }
            orbitJoins[cacheKey] = new OrbitJoinEntry
            {
                Request = request, Sections = request.Rec.TrackSections, NextSections = request.Next?.TrackSections,
                PastItsEnd = pastItsEnd, LastFlownUT = lastFlownUT, Segment = segment, Join = join, AnchorSession = anchorSession, AnchorCount = anchorCount,
            };
            string line = string.Format(CultureInfo.InvariantCulture,
                "Orbit {0} its recorded points: rec={1} vessel=\"{2}\" body={3} segmentUT=[{4:F3},{5:F3}] pastEnd={6} next={7} before={8} after={9}{10}",
                join.Active ? "joined to" : "drawn as stored beside", request.Rec.RecordingId ?? "(none)",
                request.Rec.VesselName ?? "?", segment.bodyName, segment.startUT, segment.endUT,
                request.PastEnd || pastItsEnd, request.Next?.RecordingId ?? "none", join.StartNote, join.EndNote,
                request.PointsMoved ? " pointsMoved=refly-anchors" : "");
            // Every coast near a planet is joined by the few metres to its root part.
            if (join.LargestMeters > OrbitPointJoin.ShipReachMeters)
                ParsekLog.Info("Playback", line);
            else
                ParsekLog.Verbose("Playback", line);
            return true;
        }

        /// <summary>
        /// The join a ghost past the end of <paramref name="rec"/> is drawn with on <paramref name="orbit"/>, for a
        /// reader that places something else on that orbit (the far watch's camera): the value the ghost's own
        /// coast is drawn with, whichever of the two asks first.
        /// </summary>
        internal Vector3d PastEndJoinOffset(Recording rec, OrbitSegment segment, Orbit orbit, CelestialBody body,
            Vector3d world, double ut)
        {
            var request = new OrbitJoinRequest { Rec = rec, PastEnd = true, Next = PastEndNext(rec) };
            return OrbitJoinOffset(request, segment, PastEndJoinCacheKey, orbit, body, world, ut, ut);
        }

        private const long PastEndJoinCacheKey = -(1L << 37);

        // The recording a ghost past its end coasts to, when its coast has one.
        private Recording PastEndNext(Recording rec)
            => host.policy != null && rec?.RecordingId != null
                && host.policy.continuationCoasts.TryGetValue(rec.RecordingId, out ContinuationCoast coast)
                ? coast.Takeover : null;
    }
}
