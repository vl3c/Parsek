using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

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
            internal ShipAside? BeginsAside;
            internal OrbitSegment Segment;
            internal OrbitPointJoin Join;
            // The Re-Fly anchor map the join was made beside.
            internal string AnchorSession;
            internal int AnchorCount;
        }

        // By the orbit cache's key, and gone with it (ClearOrbitPlaybackCaches). A row of a loop is a view made anew
        // over the same sections, so those tell the recording, not the object.
        private readonly Dictionary<long, OrbitJoinEntry> orbitJoins = new Dictionary<long, OrbitJoinEntry>();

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

        /// <summary>
        /// The centre of mass of the ship an orbit place is drawn for, as the points at the ends of the coast tell it:
        /// <paramref name="centre"/> in the root part's axes and <paramref name="arm"/>, a world vector, from the joined
        /// place <see cref="OrbitJoinOffset"/> gives to it. Same arguments, same frame. False when they do not tell:
        /// then the root part is drawn at the joined place whichever way the ship is turned.
        /// </summary>
        private bool TryOrbitMassCentre(OrbitJoinRequest request, OrbitSegment segment, long cacheKey, Orbit orbit,
            CelestialBody body, Vector3d world, double ut, double drawUT, out Vector3 centre, out Vector3 arm)
        {
            centre = arm = Vector3.zero;
            if (request.Rec == null || !TryGetOrbitJoin(request, segment, cacheKey, out OrbitPointJoin join)
                || !join.TryMassCentre(ut, out Vector3d local, out Vector3d along))
                return false;
            Vector3d way = OrbitPointJoin.ToFrame(along, (world - body.position).xzy, orbit.getOrbitalVelocityAtUT(drawUT)).xzy;
            if (!ParsekFlight.IsFiniteVector3d(way) || !ParsekFlight.IsFiniteVector3d(local))
                return false;
            centre = local;
            arm = way;
            return true;
        }

        /// <summary>What the orbit placement of <paramref name="ghost"/> this frame moved its root by to keep the centre of
        /// mass on the orbit; zero for any other placement. For a reader that works out the place anew.</summary>
        private Vector3d PlacedMassShift(GameObject ghost)
        {
            for (int k = lane.ghostPosEntries.Count - 1; k >= 0; k--)
                if (lane.ghostPosEntries[k].ghost == ghost)
                    return lane.ghostPosEntries[k].placedMassShift;
            return Vector3d.zero;
        }

        private bool TryGetOrbitJoin(OrbitJoinRequest request, OrbitSegment segment, long cacheKey, out OrbitPointJoin join)
        {
            string anchorSession = Rendering.RenderSessionState.CurrentSessionId;
            int anchorCount = Rendering.RenderSessionState.Count;
            bool pastItsEnd = request.Rec.IsPastItsEnd(segment);
            double lastFlownUT = request.Rec.LastFlownUT;
            ShipAside? beginsAside = request.Rec.BeginsAside;
            if (orbitJoins.TryGetValue(cacheKey, out OrbitJoinEntry entry)
                && entry.AnchorCount == anchorCount && string.Equals(entry.AnchorSession, anchorSession, StringComparison.Ordinal)
                && entry.Request.PastEnd == request.PastEnd
                && entry.PastItsEnd == pastItsEnd && entry.LastFlownUT == lastFlownUT && ShipAside.IsSame(entry.BeginsAside, beginsAside)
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
            if (!OrbitPointJoin.TryBuild(segment, request, OrbitPointJoin.DrawingBodies, out join))
            {
                ParsekLog.VerboseRateLimited("Playback", "orbit-join-no-body|" + (segment.bodyName ?? "(none)"),
                    "Orbit not joined to its points yet: body " + (segment.bodyName ?? "(none)") + " not known", 30.0);
                return false;
            }
            orbitJoins[cacheKey] = new OrbitJoinEntry
            {
                Request = request, Sections = request.Rec.TrackSections, NextSections = request.Next?.TrackSections,
                PastItsEnd = pastItsEnd, LastFlownUT = lastFlownUT, BeginsAside = beginsAside, Segment = segment, Join = join, AnchorSession = anchorSession, AnchorCount = anchorCount,
            };
            string line = string.Format(CultureInfo.InvariantCulture,
                "Orbit {0} its recorded points: rec={1} vessel=\"{2}\" body={3} segmentUT=[{4:F3},{5:F3}] pastEnd={6} next={7} before={8} after={9}{10}",
                join.Active ? "joined to" : "drawn as stored beside", request.Rec.RecordingId ?? "(none)",
                request.Rec.VesselName ?? "?", segment.bodyName, segment.startUT, segment.endUT,
                request.PastEnd || pastItsEnd, request.Next?.RecordingId ?? "none", join.StartNote, join.EndNote,
                (request.PointsMoved ? " pointsMoved=refly-anchors" : "") + FormatMassCentre(join));
            // Every coast near a planet is joined by the few metres to its root part.
            if (join.LargestMeters > OrbitPointJoin.ShipReachMeters)
                ParsekLog.Info("Playback", line);
            else
                ParsekLog.Verbose("Playback", line);
            return true;
        }

        internal static string FormatMassCentre(OrbitPointJoin join)
            => !join.TryMassCentre(join.StartUT, out Vector3d first, out _) || !join.TryMassCentre(join.EndUT, out Vector3d last, out _)
                ? " massCentre=unknown"
                : string.Format(CultureInfo.InvariantCulture, " massCentre=({0:F2},{1:F2},{2:F2})..({3:F2},{4:F2},{5:F2})",
                    first.x, first.y, first.z, last.x, last.y, last.z);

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
