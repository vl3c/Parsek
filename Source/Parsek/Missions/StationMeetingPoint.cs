using System;
using System.Collections.Generic;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The MEETING POINT of a looped mission that meets another mission's station (todo
    // LOOPED-DOCK-LIVE-STATION, plan docs section 2.1): the station's position at one recorded
    // instant E, in the body-centred inertial frame of the body it orbits. It is the one recorded
    // fact the station timing, the approach and the "station moved" rule all read
    // (StationOrbitMatch).
    //
    // VELOCITY. The station's velocity at E, in the same stored frame, is derived from the same
    // recorded data the position is: an orbital checkpoint's conic gives it exactly; recorded
    // samples give it as the coasting motion between two samples of the station (each lifted to
    // the stored frame at its own UT): their chord velocity with the point-mass gravity and its
    // rate of change taken out (StationMeetingPointMath.TryCoastingVelocity). StationOrbitMatch
    // compares it with the live orbit's velocity at the nearest point (owner ruling of 2026-12-12:
    // a station that only changed speed at the meeting point has moved too).
    //
    // FRAME. The inertial frame is the STORED element frame of TrajectoryMath.BoundaryFrame: z is
    // the body's polar axis, x is Planetarium.right (the axis a recorded OrbitSegment's LAN is
    // measured from), and a point's longitude there is body-fixed longitude + rotationAngle(E),
    // with stock's rotationAngle = initialRotation + 360 * E / rotationPeriod. A live orbit's
    // elements reach the same frame through TwoBodyOrbit.TryCreateFromSegmentStoredFrame, so the
    // meeting point and the live station are compared with no live Planetarium.Zup and no live
    // body rotation (CLAUDE.md "Orbit frames"). Pure: no Unity or KSP call.

    /// <summary>Where a <see cref="StationMeetingPoint"/> was read from.</summary>
    internal enum StationMeetingSource
    {
        /// <summary>A Relative track section anchored to the station: the chaser's body-fixed
        /// shadow sample minus the recorded anchor-local offset turned into the body frame.</summary>
        RelativeSection,

        /// <summary>A Relative track section recorded ON the station (the dock merge's mutual
        /// anchoring puts the partner's sections on the mission's own craft): the owner's own
        /// body-fixed shadow sample is the station.</summary>
        RelativeSectionOwner,

        /// <summary>A Dock branch point: the chaser's own recorded position at the dock UT (at
        /// the couple the two vessels are metres apart).</summary>
        DockBranchPoint
    }

    /// <summary>
    /// The station's recorded position at the recorded instant <see cref="UT"/>. Pure value;
    /// derived, never persisted.
    /// </summary>
    internal struct StationMeetingPoint
    {
        public StationMeetingSource Source;
        public string BodyName;
        /// <summary>The recorded instant E.</summary>
        public double UT;
        /// <summary>Body-centred position in the stored element frame at <see cref="UT"/> (metres).</summary>
        public Vector3d Inertial;
        /// <summary>The same point as body-fixed latitude / longitude (degrees) and altitude above
        /// the body radius (metres), at <see cref="UT"/>.</summary>
        public double Latitude, Longitude, Altitude;
        /// <summary>True when <see cref="InertialVelocity"/> was derived: a conic, or two usable
        /// samples of the station close enough in time
        /// (<see cref="StationMeetingPointMath.MaxVelocitySampleSpanSeconds"/>).</summary>
        public bool HasVelocity;
        /// <summary>Body-centred velocity in the stored element frame at <see cref="UT"/> (m/s),
        /// the frame of <see cref="Inertial"/>; meaningful only when <see cref="HasVelocity"/>.</summary>
        public Vector3d InertialVelocity;
    }

    internal static class StationMeetingPointMath
    {
        // A dock UT and the chaser's last sample are the same double in a production recording;
        // this only absorbs representation noise at the section ends.
        private const double CoverEpsilonSeconds = 1e-3;

        // How far past the last sample of the covering section a dock UT may sit and still read
        // that sample (a recorder commits the couple a frame after its last sample at most).
        private const double ClampToLastSampleSeconds = 1.0;

        /// <summary>
        /// The longest span between the two samples a velocity is derived from. The coasting
        /// estimate (<see cref="TryCoastingVelocity"/>) keeps terms up to the jerk; what it drops
        /// is of order r w^4 h^3 / 48 (w the orbit's angular rate, h the span), which in the
        /// tightest orbit (low Kerbin orbit, w = 0.0034 rad/s) is 0.002 m/s at 10 s, two
        /// hundredths of the station tolerance
        /// (<see cref="StationOrbitMatch.StationMoveToleranceDeltaV"/>). Recorded samples near a
        /// meeting are far denser; a sparser pair leaves the velocity unknown.
        /// </summary>
        internal const double MaxVelocitySampleSpanSeconds = 10.0;

        /// <summary>
        /// Body-fixed latitude / longitude / altitude at <paramref name="ut"/> to the stored
        /// element frame (the BoundaryFrame same-instant rule: inertial longitude = body-fixed
        /// longitude + rotationAngle(ut)). NaN vector on unusable body constants.
        /// </summary>
        internal static Vector3d BodyFixedToStoredInertial(
            double latDeg, double lonDeg, double altM, in BodyRotation body, double ut)
        {
            if (!TrajectoryMath.BoundaryFrame.IsUsable(body) || !IsFinite(ut)
                || !IsFinite(latDeg) || !IsFinite(lonDeg) || !IsFinite(altM))
                return new Vector3d(double.NaN, double.NaN, double.NaN);
            double inertialLon = lonDeg + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, ut);
            return TrajectoryMath.BoundaryFrame.BodyFixedCartesian(latDeg, inertialLon, altM, body.Radius);
        }

        /// <summary>
        /// Stock's body-local surface position (<c>GetRelSurfaceNVector</c> =
        /// <c>SphericalVector(lat, lon).xzy</c>: lon 0 on +x, lon 90 on +z, north on +y), the
        /// frame a recorded <c>srfRelRotation</c> lives in.
        /// </summary>
        internal static Vector3d BodyLocalPosition(double latDeg, double lonDeg, double altM, double radius)
        {
            double lat = latDeg * (Math.PI / 180.0);
            double lon = lonDeg * (Math.PI / 180.0);
            double r = radius + altM;
            double cosLat = Math.Cos(lat);
            return new Vector3d(r * cosLat * Math.Cos(lon), r * Math.Sin(lat), r * cosLat * Math.Sin(lon));
        }

        /// <summary>
        /// The inverse of <see cref="BodyLocalPosition"/>: latitude / longitude (degrees,
        /// longitude wrapped to (-180, 180]) and altitude above <paramref name="radius"/>.
        /// </summary>
        internal static bool TryBodyLocalToLatLonAlt(
            Vector3d bodyLocal, double radius, out double latDeg, out double lonDeg, out double altM)
        {
            latDeg = lonDeg = altM = double.NaN;
            double r = Math.Sqrt(bodyLocal.x * bodyLocal.x + bodyLocal.y * bodyLocal.y + bodyLocal.z * bodyLocal.z);
            if (!IsFinite(r) || r <= 0.0 || !IsFinite(radius))
                return false;
            double sinLat = bodyLocal.y / r;
            if (sinLat > 1.0) sinLat = 1.0;
            else if (sinLat < -1.0) sinLat = -1.0;
            latDeg = Math.Asin(sinLat) * (180.0 / Math.PI);
            lonDeg = TrajectoryMath.BoundaryFrame.WrapLongitudeDeg(
                Math.Atan2(bodyLocal.z, bodyLocal.x) * (180.0 / Math.PI));
            altM = r - radius;
            return IsFinite(latDeg) && IsFinite(lonDeg) && IsFinite(altM);
        }

        /// <summary>
        /// The station's body-local position from ONE paired Relative-section sample: the
        /// chaser's body-fixed shadow sample <paramref name="shadow"/> (lat / lon / alt +
        /// <c>srfRelRotation</c>) and the anchor-local sample <paramref name="anchorLocal"/>
        /// (lat / lon / alt fields = the metre offset <c>Inverse(anchor.rotation) * (chaser - anchor)</c>,
        /// rotation = <c>Inverse(anchor.rotation) * chaser.rotation</c>). The anchor's body-local
        /// attitude is <c>srfRel * Inverse(localRot)</c>, so the offset in the body frame is
        /// <c>srfRel * Inverse(localRot) * offset</c> and the station is the chaser minus it.
        /// Every quaternion product runs in doubles (no Unity call).
        /// </summary>
        internal static bool TryStationBodyLocalFromRelativePair(
            TrajectoryPoint shadow, TrajectoryPoint anchorLocal, double radius, out Vector3d stationBodyLocal)
        {
            stationBodyLocal = new Vector3d(double.NaN, double.NaN, double.NaN);
            if (!IsFinite(shadow.latitude) || !IsFinite(shadow.longitude) || !IsFinite(shadow.altitude)
                || !IsFinite(anchorLocal.latitude) || !IsFinite(anchorLocal.longitude)
                || !IsFinite(anchorLocal.altitude) || !IsFinite(radius))
                return false;
            if (!TryNormalize(shadow.rotation, out double fx, out double fy, out double fz, out double fw))
                return false;
            if (!TryNormalize(anchorLocal.rotation, out double lx, out double ly, out double lz, out double lw))
                return false;

            var offset = new Vector3d(anchorLocal.latitude, anchorLocal.longitude, anchorLocal.altitude);
            // Inverse(localRot) of a unit quaternion is its conjugate.
            Vector3d inAnchorAttitude = Rotate(-lx, -ly, -lz, lw, offset);
            Vector3d bodyOffset = Rotate(fx, fy, fz, fw, inAnchorAttitude);
            Vector3d chaser = BodyLocalPosition(shadow.latitude, shadow.longitude, shadow.altitude, radius);
            stationBodyLocal = new Vector3d(
                chaser.x - bodyOffset.x, chaser.y - bodyOffset.y, chaser.z - bodyOffset.z);
            return IsFinite(stationBodyLocal.x) && IsFinite(stationBodyLocal.y) && IsFinite(stationBodyLocal.z);
        }

        /// <summary>
        /// The meeting point from a Relative section anchored to the station: E = the first
        /// shadow sample at or after <paramref name="notBeforeUT"/> that has an anchor-local sample
        /// at the same UT (the recorder writes both surfaces per sample). When
        /// <paramref name="ownerIsStation"/> the section was recorded on the station itself
        /// (mutual anchoring after a dock), so the owner's shadow sample IS the station and no
        /// offset is subtracted. False when the section is not Relative, a surface is missing,
        /// no paired sample exists, or the body constants are unusable.
        /// </summary>
        internal static bool TryFromRelativeSection(
            TrackSection section, double notBeforeUT, bool ownerIsStation,
            Func<string, BodyRotation?> bodies, out StationMeetingPoint meeting)
        {
            meeting = default;
            if (section.referenceFrame != ReferenceFrame.Relative || bodies == null)
                return false;
            List<TrajectoryPoint> shadow = section.bodyFixedFrames;
            List<TrajectoryPoint> local = section.frames;
            if (shadow == null || shadow.Count == 0)
                return false;
            if (!ownerIsStation && (local == null || local.Count == 0))
                return false;

            for (int i = 0; i < shadow.Count; i++)
            {
                TrajectoryPoint s = shadow[i];
                if (!IsFinite(s.ut) || s.ut < notBeforeUT - CoverEpsilonSeconds)
                    continue;
                BodyRotation? maybeBody = bodies(s.bodyName);
                if (!maybeBody.HasValue || !TrajectoryMath.BoundaryFrame.IsUsable(maybeBody.Value))
                    return false;
                BodyRotation body = maybeBody.Value;

                if (!TryStationLatLonAltAtShadowSample(s, local, ownerIsStation, body.Radius,
                        out double lat, out double lon, out double alt))
                    continue;
                StationMeetingSource source = ownerIsStation
                    ? StationMeetingSource.RelativeSectionOwner
                    : StationMeetingSource.RelativeSection;
                if (!TryBuild(source, s.bodyName, s.ut, lat, lon, alt, body, out meeting))
                    return false;

                // The velocity: the station at the next shadow sample (else the previous one) of
                // the same section and body, lifted at its own UT.
                for (int pass = 0; pass < 2 && !meeting.HasVelocity; pass++)
                {
                    int k = pass == 0 ? i + 1 : i - 1;
                    if (k < 0 || k >= shadow.Count)
                        continue;
                    TrajectoryPoint n = shadow[k];
                    if (!IsFinite(n.ut) || n.ut == s.ut
                        || !string.Equals(n.bodyName, s.bodyName, StringComparison.Ordinal)
                        || !TryStationLatLonAltAtShadowSample(n, local, ownerIsStation, body.Radius,
                            out double nLat, out double nLon, out double nAlt))
                        continue;
                    Vector3d pn = BodyFixedToStoredInertial(nLat, nLon, nAlt, body, n.ut);
                    if (TryCoastingVelocity(meeting.Inertial, s.ut, pn, n.ut, s.ut, body.GravParameter,
                            out Vector3d velocity))
                    {
                        meeting.InertialVelocity = velocity;
                        meeting.HasVelocity = true;
                    }
                }
                return true;
            }
            return false;
        }

        // The station's body-fixed latitude / longitude / altitude at one shadow sample: the
        // owner's own sample when it is the station, else the chaser's sample minus the paired
        // anchor-local offset (no paired sample: false).
        private static bool TryStationLatLonAltAtShadowSample(
            TrajectoryPoint s, List<TrajectoryPoint> local, bool ownerIsStation, double radius,
            out double lat, out double lon, out double alt)
        {
            lat = lon = alt = double.NaN;
            Vector3d stationLocal;
            if (ownerIsStation)
            {
                stationLocal = BodyLocalPosition(s.latitude, s.longitude, s.altitude, radius);
            }
            else
            {
                int j = FindSampleAtUT(local, s.ut);
                if (j < 0)
                    return false;
                if (!TryStationBodyLocalFromRelativePair(s, local[j], radius, out stationLocal))
                    return false;
            }
            return TryBodyLocalToLatLonAlt(stationLocal, radius, out lat, out lon, out alt);
        }

        /// <summary>
        /// The velocity at <paramref name="ut"/> of a body coasting under the point-mass gravity
        /// <paramref name="gravParameter"/> that is at <paramref name="pa"/> at
        /// <paramref name="ta"/> and at <paramref name="pb"/> at <paramref name="tb"/> (any order;
        /// body-centred, one inertial frame). The chord velocity is the mean velocity over the
        /// span, which is the mid-span velocity plus jerk * h^2 / 24; the velocity at
        /// <paramref name="ut"/> is the mid-span velocity carried by the gravity and its rate of
        /// change (jerk = -mu / r^3 (v - 3 (r . v) r / r^2)). Purely Cartesian (no element
        /// conversion, whose rounding a short span would magnify). False for a span of zero,
        /// one longer than <see cref="MaxVelocitySampleSpanSeconds"/>, an instant more than
        /// <see cref="ClampToLastSampleSeconds"/> outside it, or non-finite input.
        /// </summary>
        internal static bool TryCoastingVelocity(
            Vector3d pa, double ta, Vector3d pb, double tb, double ut, double gravParameter,
            out Vector3d velocity)
        {
            velocity = new Vector3d(double.NaN, double.NaN, double.NaN);
            if (!IsFinite(ta) || !IsFinite(tb) || !IsFinite(ut)
                || !IsFinite(gravParameter) || gravParameter <= 0.0
                || !IsFinite(pa.x) || !IsFinite(pa.y) || !IsFinite(pa.z)
                || !IsFinite(pb.x) || !IsFinite(pb.y) || !IsFinite(pb.z))
                return false;
            if (tb < ta)
            {
                Vector3d tp = pa; pa = pb; pb = tp;
                double tt = ta; ta = tb; tb = tt;
            }
            double h = tb - ta;
            if (!(h > 0.0) || h > MaxVelocitySampleSpanSeconds)
                return false;
            if (ut < ta - ClampToLastSampleSeconds || ut > tb + ClampToLastSampleSeconds)
                return false;

            double cx = (pb.x - pa.x) / h, cy = (pb.y - pa.y) / h, cz = (pb.z - pa.z) / h;
            // The mid-span position: the chord midpoint minus the sag of the arc (a h^2 / 8).
            double mx = 0.5 * (pa.x + pb.x), my = 0.5 * (pa.y + pb.y), mz = 0.5 * (pa.z + pb.z);
            Gravity(mx, my, mz, gravParameter, out double gx, out double gy, out double gz);
            double sag = h * h / 8.0;
            mx -= gx * sag; my -= gy * sag; mz -= gz * sag;
            Gravity(mx, my, mz, gravParameter, out gx, out gy, out gz);

            double r2 = mx * mx + my * my + mz * mz;
            double r = Math.Sqrt(r2);
            if (!IsFinite(r) || r <= 0.0)
                return false;
            double k = -gravParameter / (r2 * r);
            double rv = (mx * cx + my * cy + mz * cz) / r2;
            double jx = k * (cx - 3.0 * rv * mx);
            double jy = k * (cy - 3.0 * rv * my);
            double jz = k * (cz - 3.0 * rv * mz);

            double chordTerm = h * h / 24.0;
            double d = ut - 0.5 * (ta + tb);
            double half = 0.5 * d * d;
            velocity = new Vector3d(
                cx - jx * chordTerm + gx * d + jx * half,
                cy - jy * chordTerm + gy * d + jy * half,
                cz - jz * chordTerm + gz * d + jz * half);
            return IsFinite(velocity.x) && IsFinite(velocity.y) && IsFinite(velocity.z);
        }

        private static void Gravity(double x, double y, double z, double mu,
            out double gx, out double gy, out double gz)
        {
            double r2 = x * x + y * y + z * z;
            double r = Math.Sqrt(r2);
            double k = r > 0.0 ? -mu / (r2 * r) : double.NaN;
            gx = k * x; gy = k * y; gz = k * z;
        }

        /// <summary>
        /// The meeting point from a Dock branch point at <paramref name="dockUT"/>: the docking
        /// ship's own recorded position at that instant, read from the track section covering it
        /// (an Absolute section's samples, a Relative section's body-fixed shadow, or an orbital
        /// checkpoint's conic). Bracketing samples are each lifted to the stored frame at their
        /// own UT and interpolated there. False when no section covers the dock UT or the data
        /// does not resolve.
        /// </summary>
        internal static bool TryFromDockBranchPoint(
            Recording chaser, double dockUT,
            Func<string, BodyRotation?> bodies, out StationMeetingPoint meeting)
        {
            meeting = default;
            if (chaser?.TrackSections == null || bodies == null || !IsFinite(dockUT))
                return false;

            // The LAST section covering the dock UT: at a section boundary the later section is
            // the one the recorder was writing at the couple.
            int covering = -1;
            for (int i = 0; i < chaser.TrackSections.Count; i++)
            {
                TrackSection sec = chaser.TrackSections[i];
                if (dockUT >= sec.startUT - CoverEpsilonSeconds
                    && dockUT <= sec.endUT + ClampToLastSampleSeconds)
                    covering = i;
            }
            if (covering < 0)
                return false;
            TrackSection section = chaser.TrackSections[covering];

            if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                return TryFromCheckpoints(section.checkpoints, dockUT, bodies, out meeting);

            List<TrajectoryPoint> samples = section.referenceFrame == ReferenceFrame.Relative
                ? section.bodyFixedFrames
                : section.frames;
            return TryInterpolateSamples(samples, dockUT, bodies, out meeting);
        }

        private static bool TryFromCheckpoints(
            List<OrbitSegment> checkpoints, double ut,
            Func<string, BodyRotation?> bodies, out StationMeetingPoint meeting)
        {
            meeting = default;
            if (!TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(
                    checkpoints, ut, bodies, out string bodyName,
                    out double lat, out double lon, out double alt))
                return false;
            BodyRotation? maybeBody = bodies(bodyName);
            if (!maybeBody.HasValue)
                return false;
            if (!TryBuild(StationMeetingSource.DockBranchPoint, bodyName, ut, lat, lon, alt,
                    maybeBody.Value, out meeting))
                return false;
            // The velocity of the same conic (the segment pick TryOrbitSegmentBodyFixedAtUT made),
            // in the same stored frame.
            if (TrajectoryMath.TryPickOrbitSegmentForBoundaryUT(checkpoints, ut, out OrbitSegment seg)
                && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, maybeBody.Value.GravParameter, out TwoBodyOrbit orbit))
            {
                orbit.GetStateAtUT(ut, out _, out Vector3d velocity);
                if (IsFinite(velocity.x) && IsFinite(velocity.y) && IsFinite(velocity.z))
                {
                    meeting.InertialVelocity = velocity;
                    meeting.HasVelocity = true;
                }
            }
            return true;
        }

        private static bool TryInterpolateSamples(
            List<TrajectoryPoint> samples, double ut,
            Func<string, BodyRotation?> bodies, out StationMeetingPoint meeting)
        {
            meeting = default;
            if (samples == null || samples.Count == 0)
                return false;

            int after = -1;
            for (int i = 0; i < samples.Count; i++)
            {
                if (samples[i].ut >= ut)
                {
                    after = i;
                    break;
                }
            }

            int ia;
            int ib;
            if (after < 0)
            {
                // Past the last sample: read it when the dock UT sits within the clamp window.
                ia = ib = samples.Count - 1;
                if (ut - samples[ia].ut > ClampToLastSampleSeconds)
                    return false;
            }
            else if (after == 0 || Math.Abs(samples[after].ut - ut) <= CoverEpsilonSeconds)
            {
                ia = ib = after;
                if (after == 0 && samples[ia].ut - ut > ClampToLastSampleSeconds)
                    return false;
            }
            else
            {
                ia = after - 1;
                ib = after;
            }
            TrajectoryPoint a = samples[ia];
            TrajectoryPoint b = samples[ib];

            BodyRotation? maybeBody = bodies(b.bodyName);
            if (!maybeBody.HasValue || !TrajectoryMath.BoundaryFrame.IsUsable(maybeBody.Value))
                return false;
            BodyRotation body = maybeBody.Value;
            if (!string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal))
            {
                a = b; // an SOI change between the two samples: the later one names the body
                ia = ib;
            }

            Vector3d pa = BodyFixedToStoredInertial(a.latitude, a.longitude, a.altitude, body, a.ut);
            Vector3d pb = BodyFixedToStoredInertial(b.latitude, b.longitude, b.altitude, body, b.ut);
            double span = b.ut - a.ut;
            double t = span > 0.0 ? (ut - a.ut) / span : 0.0;
            if (t < 0.0) t = 0.0;
            else if (t > 1.0) t = 1.0;
            var inertial = new Vector3d(
                pa.x + (pb.x - pa.x) * t,
                pa.y + (pb.y - pa.y) * t,
                pa.z + (pb.z - pa.z) * t);
            // The meeting instant is the dock UT itself even when a single sample is read: the
            // body-fixed lowering below is the point at E (sub-second clamp, metres at most).
            double instant = span > 0.0 ? ut : a.ut;
            if (!TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                    inertial, body, instant, out double lat, out double lon, out double alt))
                return false;
            meeting = new StationMeetingPoint
            {
                Source = StationMeetingSource.DockBranchPoint,
                BodyName = b.bodyName,
                UT = instant,
                Inertial = inertial,
                Latitude = lat,
                Longitude = lon,
                Altitude = alt,
            };
            if (!(IsFinite(inertial.x) && IsFinite(inertial.y) && IsFinite(inertial.z)))
                return false;

            // The velocity: the two samples the position read, or the one sample and its
            // neighbour (the next, else the previous) on the same body, each lifted at its own UT.
            Vector3d p1 = pa, p2 = pb;
            double t1 = a.ut, t2 = b.ut;
            bool havePair = ia != ib;
            for (int pass = 0; pass < 2 && !havePair; pass++)
            {
                int k = pass == 0 ? ia + 1 : ia - 1;
                if (k < 0 || k >= samples.Count)
                    continue;
                TrajectoryPoint n = samples[k];
                if (!IsFinite(n.ut) || n.ut == a.ut
                    || !string.Equals(n.bodyName, a.bodyName, StringComparison.Ordinal))
                    continue;
                p2 = BodyFixedToStoredInertial(n.latitude, n.longitude, n.altitude, body, n.ut);
                t2 = n.ut;
                havePair = true;
            }
            if (havePair && TryCoastingVelocity(p1, t1, p2, t2, instant, body.GravParameter, out Vector3d velocity))
            {
                meeting.InertialVelocity = velocity;
                meeting.HasVelocity = true;
            }
            return true;
        }

        private static bool TryBuild(
            StationMeetingSource source, string bodyName, double ut,
            double lat, double lon, double alt, in BodyRotation body, out StationMeetingPoint meeting)
        {
            meeting = default;
            Vector3d inertial = BodyFixedToStoredInertial(lat, lon, alt, body, ut);
            if (!IsFinite(inertial.x) || !IsFinite(inertial.y) || !IsFinite(inertial.z))
                return false;
            meeting = new StationMeetingPoint
            {
                Source = source,
                BodyName = bodyName,
                UT = ut,
                Inertial = inertial,
                Latitude = lat,
                Longitude = TrajectoryMath.BoundaryFrame.WrapLongitudeDeg(lon),
                Altitude = alt,
            };
            return true;
        }

        private static int FindSampleAtUT(List<TrajectoryPoint> samples, double ut)
        {
            for (int i = 0; i < samples.Count; i++)
            {
                if (Math.Abs(samples[i].ut - ut) <= 1e-6)
                    return i;
            }
            return -1;
        }

        private static bool TryNormalize(
            UnityEngine.Quaternion q, out double x, out double y, out double z, out double w)
        {
            x = q.x; y = q.y; z = q.z; w = q.w;
            double mag = Math.Sqrt(x * x + y * y + z * z + w * w);
            if (!IsFinite(mag) || mag < 1e-9)
                return false;
            x /= mag; y /= mag; z /= mag; w /= mag;
            return true;
        }

        /// <summary>Rotates <paramref name="v"/> by the unit quaternion (x, y, z, w), Unity's
        /// convention (<c>q * v</c>), in doubles.</summary>
        internal static Vector3d Rotate(double x, double y, double z, double w, Vector3d v)
        {
            // t = 2 * (q.xyz x v); v' = v + w * t + q.xyz x t
            double tx = 2.0 * (y * v.z - z * v.y);
            double ty = 2.0 * (z * v.x - x * v.z);
            double tz = 2.0 * (x * v.y - y * v.x);
            return new Vector3d(
                v.x + w * tx + (y * tz - z * ty),
                v.y + w * ty + (z * tx - x * tz),
                v.z + w * tz + (x * ty - y * tx));
        }

        private static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }
}
