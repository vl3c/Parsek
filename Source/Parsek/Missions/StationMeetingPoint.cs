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
    // VELOCITY. The STATION's velocity at E, in the same stored frame, from recorded data of the
    // station itself, never of the docking ship (which closes on it at its contact speed). A
    // Relative section gives the station at its samples nearest E (each lifted to the stored
    // frame at its own UT): each neighbouring pair's coasting velocity, the chord velocity with
    // the point-mass gravity and its rate of change taken out
    // (StationMeetingPointMath.TryCoastingVelocity), and the readings must agree
    // (TryRobustSampleVelocity: one sample a physics frame off its UT reads tens of m/s off over
    // a 0.2 s pair, so no single pair decides). A Dock branch point
    // gives it from the docked stack's first coasting samples after the dock (the stack moves
    // with the station: the docking ship's share of the closing speed is its mass fraction),
    // else from a recording of the station itself around the dock, either carried to the dock UT
    // on its own conic; else no velocity, and only the distance decides. StationOrbitMatch
    // compares it with the live orbit's velocity at the nearest point (owner ruling of 2026-12-12:
    // a station that changed speed at the meeting point has moved too).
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

    /// <summary>Where a <see cref="StationMeetingPoint"/>'s station velocity was read from.</summary>
    internal enum StationVelocitySource
    {
        /// <summary>No velocity: only the distance decides.</summary>
        None,
        /// <summary>The station's own positions at two samples of the Relative section the
        /// meeting point was read from.</summary>
        SectionSamples,
        /// <summary>The docked stack (the dock branch point's merged child) at its first coasting
        /// samples or conic after the dock, carried back to the dock UT.</summary>
        DockedStack,
        /// <summary>A recording of the station itself (another tree) around the dock UT.</summary>
        StationRecording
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
        /// <summary>True when <see cref="InertialVelocity"/> was derived (see
        /// <see cref="VelocitySource"/>): two usable samples of the station close enough in time
        /// (<see cref="StationMeetingPointMath.MaxVelocitySampleSpanSeconds"/>), or a conic.</summary>
        public bool HasVelocity;
        /// <summary>What <see cref="InertialVelocity"/> was read from; None without one.</summary>
        public StationVelocitySource VelocitySource;
        /// <summary>Body-centred velocity in the stored element frame at <see cref="UT"/> (m/s),
        /// the frame of <see cref="Inertial"/>; meaningful only when <see cref="HasVelocity"/>.</summary>
        public Vector3d InertialVelocity;
        /// <summary>True when the docked stack's first section after the dock was too short to read a
        /// speed from (<see cref="StationMeetingPointMath.StubSectionSeconds"/>) and the coasting
        /// section touching it gave <see cref="SettledVelocity"/>.</summary>
        public bool HasSettledVelocity;
        /// <summary>The second reading, same frame and instant as <see cref="InertialVelocity"/>. Read
        /// only where the first one says the station changed speed
        /// (<see cref="StationOrbitMatch.Classify"/>), so it never turns a match into a move.</summary>
        public Vector3d SettledVelocity;
        /// <summary>True when the flight's own recordings say where they leave the station
        /// (<see cref="StationLeftOrbit"/>): its place and velocity at <see cref="LeftUT"/>, same frame and
        /// body. An untouched station is on that orbit, whatever the flight did to it after the dock.</summary>
        public bool HasLeft;
        public double LeftUT;
        public Vector3d LeftInertial;
        public Vector3d LeftVelocity;
        /// <summary>That reading is the station's own, not the last of the pair it was docked in: the push
        /// of the undock is in it.</summary>
        public bool LeftAlone;
        /// <summary>How far the ship of this meeting can follow the station when it is farther off than a push may bring
        /// it; null when its recording is not known.</summary>
        public IStationReach Reach;
        /// <summary>Of <see cref="BodyName"/>; 0 when not read. For the player's text
        /// (<see cref="StationOrbitShape"/>), which names this orbit also for a station that is at another body now.</summary>
        public double BodyGravParameter, BodyRadius;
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
        /// tightest orbit (low Kerbin orbit, w = 0.0034 rad/s) is 0.002 m/s at 10 s, a ten
        /// thousandth of the station speed limit
        /// (<see cref="StationOrbitMatch.ReachOfAPush"/>). Recorded
        /// samples near a meeting are far denser; a sparser pair leaves the velocity unknown. The
        /// same bound caps how far after the dock the docked stack's first section may start.
        /// </summary>
        internal const double MaxVelocitySampleSpanSeconds = 10.0;

        /// <summary>
        /// A docked stack's first section shorter than this holds only the couple's own samples:
        /// two of them one physics tick apart read the speed about 0.76 m/s off on every recorded dock
        /// (StationSpeedFixtureTests), against the station speed limit of 2 m/s. The section after it is read too
        /// (<see cref="TrySettledStationVelocity"/>).
        /// </summary>
        internal const double StubSectionSeconds = 1.0;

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

                // The velocity: the station at the section's samples nearest E (same body), each
                // lifted at its own UT, read robustly (TryRobustSampleVelocity).
                BodyRotation sampleBody = body;
                List<TrajectoryPoint> localSamples = local;
                bool owner = ownerIsStation;
                string bodyName = s.bodyName;
                if (TryRobustSampleVelocity(shadow, section.startUT, section.endUT, s.ut, s.ut - VelocityWindowSeconds,
                        s.ut + VelocityWindowSeconds, sampleBody,
                        (TrajectoryPoint n, out Vector3d pn) =>
                        {
                            pn = default;
                            if (!string.Equals(n.bodyName, bodyName, StringComparison.Ordinal)
                                || !TryStationLatLonAltAtShadowSample(n, localSamples, owner, sampleBody.Radius,
                                    out double nLat, out double nLon, out double nAlt))
                                return false;
                            pn = BodyFixedToStoredInertial(nLat, nLon, nAlt, sampleBody, n.ut);
                            return true;
                        },
                        out Vector3d velocity))
                {
                    meeting.InertialVelocity = velocity;
                    meeting.HasVelocity = true;
                    meeting.VelocitySource = StationVelocitySource.SectionSamples;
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

        /// <summary>As <see cref="TryFromDockBranchPoint(Recording, double, Recording, Recording, Func{string, BodyRotation?}, out StationMeetingPoint)"/>
        /// with no docked stack and no station recording: the position only, no velocity.</summary>
        internal static bool TryFromDockBranchPoint(
            Recording chaser, double dockUT,
            Func<string, BodyRotation?> bodies, out StationMeetingPoint meeting)
        {
            return TryFromDockBranchPoint(chaser, dockUT, null, null, bodies, out meeting);
        }

        /// <summary>
        /// The meeting point from a Dock branch point at <paramref name="dockUT"/>: the docking
        /// ship's own recorded position at that instant, read from the track section covering it
        /// (an Absolute section's samples, a Relative section's body-fixed shadow, or an orbital
        /// checkpoint's conic). Bracketing samples are each lifted to the stored frame at their
        /// own UT and interpolated there. False when no section covers the dock UT or the data
        /// does not resolve.
        /// <para>The station's velocity there is never the docking ship's (at contact it still
        /// closes on the station): it is the docked stack's
        /// (<paramref name="dockedStack"/>, the branch point's merged child) first coasting
        /// samples after the dock, else <paramref name="stationRecording"/>'s (a recording of the
        /// station itself) around the dock, each carried to the dock UT on its own conic
        /// (<see cref="TryStationVelocityAfterDock"/>, <see cref="TryStationVelocityAround"/>);
        /// else none.</para>
        /// </summary>
        internal static bool TryFromDockBranchPoint(
            Recording chaser, double dockUT, Recording dockedStack, Recording stationRecording,
            Func<string, BodyRotation?> bodies, out StationMeetingPoint meeting)
        {
            if (!TryDockPosition(chaser, dockUT, bodies, out meeting))
                return false;
            BodyRotation? maybeBody = bodies(meeting.BodyName);
            if (!maybeBody.HasValue || !TrajectoryMath.BoundaryFrame.IsUsable(maybeBody.Value))
                return true;
            BodyRotation body = maybeBody.Value;
            if (TryStationVelocityAfterDock(dockedStack, meeting.UT, body, out Vector3d velocity))
            {
                meeting.InertialVelocity = velocity;
                meeting.HasVelocity = true;
                meeting.VelocitySource = StationVelocitySource.DockedStack;
                meeting.HasSettledVelocity = TrySettledStationVelocity(
                    dockedStack, meeting.UT, body, out meeting.SettledVelocity);
            }
            else if (TryStationVelocityAround(stationRecording, meeting.UT, body, out velocity))
            {
                meeting.InertialVelocity = velocity;
                meeting.HasVelocity = true;
                meeting.VelocitySource = StationVelocitySource.StationRecording;
            }
            return true;
        }

        /// <summary>Where <paramref name="ship"/> itself was at <paramref name="ut"/>, read as its dock is
        /// (<see cref="TryFromDockBranchPoint(Recording, double, Func{string, BodyRotation?}, out StationMeetingPoint)"/>).
        /// Pure.</summary>
        internal static bool TryShipAt(
            Recording ship, double ut, Func<string, BodyRotation?> bodies, out StationMeetingPoint at)
            => TryDockPosition(ship, ut, bodies, out at);

        private static bool TryDockPosition(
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
            return TryBuild(StationMeetingSource.DockBranchPoint, bodyName, ut, lat, lon, alt,
                maybeBody.Value, out meeting);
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

            TrajectoryPoint a;
            TrajectoryPoint b;
            if (after < 0)
            {
                // Past the last sample: read it when the dock UT sits within the clamp window.
                a = b = samples[samples.Count - 1];
                if (ut - a.ut > ClampToLastSampleSeconds)
                    return false;
            }
            else if (after == 0 || Math.Abs(samples[after].ut - ut) <= CoverEpsilonSeconds)
            {
                a = b = samples[after];
                if (after == 0 && a.ut - ut > ClampToLastSampleSeconds)
                    return false;
            }
            else
            {
                a = samples[after - 1];
                b = samples[after];
            }

            BodyRotation? maybeBody = bodies(b.bodyName);
            if (!maybeBody.HasValue || !TrajectoryMath.BoundaryFrame.IsUsable(maybeBody.Value))
                return false;
            BodyRotation body = maybeBody.Value;
            if (!string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal))
                a = b; // an SOI change between the two samples: the later one names the body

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
            return IsFinite(inertial.x) && IsFinite(inertial.y) && IsFinite(inertial.z);
        }

        /// <summary>
        /// The station's velocity at the dock UT <paramref name="dockUT"/> from the docked stack
        /// <paramref name="stack"/> (the dock branch point's merged child): its first track
        /// section that ends after the dock, read only when it coasts (not
        /// <see cref="SegmentEnvironment.ExoPropulsive"/>) on <paramref name="body"/>. An orbital
        /// checkpoint's conic gives the velocity at the dock UT directly; samples after the dock
        /// (the stack's own motion, past the couple's sample) give it through
        /// <see cref="TryRobustSampleVelocity"/>, carried back to the dock UT. A stack moves with the
        /// station: the docking ship's share of its closing speed is its mass fraction of the
        /// stack. False when nothing qualifies. Pure.
        /// </summary>
        internal static bool TryStationVelocityAfterDock(
            Recording stack, double dockUT, in BodyRotation body, out Vector3d velocity)
        {
            velocity = new Vector3d(double.NaN, double.NaN, double.NaN);
            if (stack?.TrackSections == null || !IsFinite(dockUT)
                || !TrajectoryMath.BoundaryFrame.IsUsable(body))
                return false;
            for (int i = 0; i < stack.TrackSections.Count; i++)
            {
                TrackSection sec = stack.TrackSections[i];
                if (!(sec.endUT > dockUT + CoverEpsilonSeconds))
                    continue;
                // The first section after the dock decides: a later one may follow a burn.
                if (sec.environment == SegmentEnvironment.ExoPropulsive
                    || sec.startUT - dockUT > MaxVelocitySampleSpanSeconds)
                    return false;
                return TryReadStackSection(sec, dockUT, body, out velocity);
            }
            return false;
        }

        private static bool TryReadStackSection(
            TrackSection sec, double dockUT, in BodyRotation body, out Vector3d velocity)
        {
            velocity = new Vector3d(double.NaN, double.NaN, double.NaN);
            if (sec.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                return TryConicVelocityAt(sec.checkpoints, Math.Max(dockUT, sec.startUT), dockUT, body,
                    out velocity);
            List<TrajectoryPoint> samples = sec.referenceFrame == ReferenceFrame.Relative
                ? sec.bodyFixedFrames
                : sec.frames;
            if (samples == null)
                return false;
            // Past the couple's sample: the stack's own motion.
            return TryRobustSampleVelocity(samples, sec.startUT, sec.endUT, dockUT, dockUT + CoverEpsilonSeconds,
                dockUT + MaxVelocitySampleSpanSeconds, body, OwnSamplePosition(body), out velocity);
        }

        /// <summary>
        /// The second reading behind <see cref="TryStationVelocityAfterDock"/>: when the stack's first
        /// section after the dock is a stub (sampled under <see cref="StubSectionSeconds"/> past the
        /// dock), the velocity of the section touching its end, read the same way and only when that one
        /// coasts too and lasts longer than a stub itself. False when the first section is long enough
        /// or nothing qualifies. Pure.
        /// </summary>
        internal static bool TrySettledStationVelocity(
            Recording stack, double dockUT, in BodyRotation body, out Vector3d velocity)
        {
            velocity = new Vector3d(double.NaN, double.NaN, double.NaN);
            if (stack?.TrackSections == null || !IsFinite(dockUT)
                || !TrajectoryMath.BoundaryFrame.IsUsable(body))
                return false;
            for (int i = 0; i + 1 < stack.TrackSections.Count; i++)
            {
                TrackSection stub = stack.TrackSections[i];
                if (!(stub.endUT > dockUT + CoverEpsilonSeconds))
                    continue;
                TrackSection next = stack.TrackSections[i + 1];
                if (stub.referenceFrame == ReferenceFrame.OrbitalCheckpoint
                    || stub.endUT - Math.Max(dockUT, stub.startUT) >= StubSectionSeconds
                    || next.environment == SegmentEnvironment.ExoPropulsive
                    || Math.Abs(next.startUT - stub.endUT) > StubSectionSeconds
                    || next.endUT - next.startUT < StubSectionSeconds)
                    return false;
                return TryReadStackSection(next, dockUT, body, out velocity);
            }
            return false;
        }

        /// <summary>
        /// The station's velocity at <paramref name="ut"/> from a recording of the station itself
        /// (<paramref name="station"/>): the track section covering <paramref name="ut"/>, read
        /// only when it coasts on <paramref name="body"/>. A checkpoint's conic gives it directly;
        /// the section's samples nearest <paramref name="ut"/> give it through
        /// <see cref="TryRobustSampleVelocity"/>. False when nothing qualifies. Pure.
        /// </summary>
        internal static bool TryStationVelocityAround(
            Recording station, double ut, in BodyRotation body, out Vector3d velocity)
        {
            velocity = new Vector3d(double.NaN, double.NaN, double.NaN);
            if (station?.TrackSections == null || !IsFinite(ut)
                || !TrajectoryMath.BoundaryFrame.IsUsable(body))
                return false;
            int covering = -1;
            for (int i = 0; i < station.TrackSections.Count; i++)
            {
                TrackSection sec = station.TrackSections[i];
                if (ut >= sec.startUT - CoverEpsilonSeconds && ut <= sec.endUT + CoverEpsilonSeconds)
                {
                    covering = i;
                    break; // the earlier section at a boundary: before the couple's impulse
                }
            }
            if (covering < 0)
                return false;
            TrackSection section = station.TrackSections[covering];
            if (section.environment == SegmentEnvironment.ExoPropulsive)
                return false;
            if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                return TryConicVelocityAt(section.checkpoints, ut, ut, body, out velocity);
            List<TrajectoryPoint> samples = section.referenceFrame == ReferenceFrame.Relative
                ? section.bodyFixedFrames
                : section.frames;
            return TryRobustSampleVelocity(samples, section.startUT, section.endUT, ut, ut - VelocityWindowSeconds,
                ut + VelocityWindowSeconds, body, OwnSamplePosition(body), out velocity);
        }

        /// <summary>The recorded vessel's own place and coasting velocity at <paramref name="ut"/>, at or near
        /// the end of <paramref name="section"/>, from its last samples. Pure.</summary>
        internal static bool TryStateAtSectionEnd(
            in TrackSection section, double ut, in BodyRotation body, out Vector3d place, out Vector3d velocity)
        {
            place = velocity = new Vector3d(double.NaN, double.NaN, double.NaN);
            List<TrajectoryPoint> samples = section.referenceFrame == ReferenceFrame.Relative
                ? section.bodyFixedFrames
                : section.frames;
            string name = body.BodyName;
            BodyRotation known = body;
            if (!TryInterpolateSamples(samples, ut, b => b == name ? known : (BodyRotation?)null, out StationMeetingPoint at)
                || !TryRobustSampleVelocity(samples, section.startUT, section.endUT, at.UT, at.UT - MaxVelocitySampleSpanSeconds,
                    at.UT + CoverEpsilonSeconds, body, OwnSamplePosition(body), out velocity))
                return false;
            place = at.Inertial;
            return true;
        }

        /// <summary>The station's stored-frame position at one recorded sample; false when the
        /// sample does not give one.</summary>
        internal delegate bool SamplePosition(TrajectoryPoint sample, out Vector3d position);

        // A recording's own sample on `body` (the sample is the station itself).
        private static SamplePosition OwnSamplePosition(BodyRotation body)
        {
            return (TrajectoryPoint s, out Vector3d p) =>
            {
                p = default;
                if (!string.Equals(s.bodyName, body.BodyName, StringComparison.Ordinal))
                    return false;
                p = BodyFixedToStoredInertial(s.latitude, s.longitude, s.altitude, body, s.ut);
                return IsFinite(p.x) && IsFinite(p.y) && IsFinite(p.z);
            };
        }

        /// <summary>How far (s) either side of the instant a velocity reading looks for samples,
        /// so that any two of them span at most <see cref="MaxVelocitySampleSpanSeconds"/>. A
        /// reading taken off the instant is carried to it on its conic (exact for a coast).</summary>
        internal const double VelocityWindowSeconds = 0.5 * MaxVelocitySampleSpanSeconds;

        // How much wider the window is where it holds a single sample: 8.5 s either side (ParsekSettings.GetMaxSampleInterval).
        private const double SparseWindows = 1.7;

        /// <summary>The most samples, spread evenly over the window, one velocity reading uses.</summary>
        internal const int MaxVelocitySamples = 8;

        /// <summary>
        /// How far apart (m/s) two pair readings may be and still read as the same velocity:
        /// a third of the smallest speed limit a station has (<see cref="StationOrbitMatch.ReachOfAPush"/>, 3 m/s round Gilly). A
        /// sample whose position is a physics frame off its stamped UT (seen on a Relative
        /// section's opening sample, todo ROUTE-STATION-SPEED-CHECK-FALSE-MOVED) reads tens of
        /// m/s off over a 0.2 s pair.
        /// </summary>
        internal const double VelocityPairAgreementMetersPerSecond = 1.0;

        /// <summary>
        /// The station's velocity at <paramref name="ut"/> from the recorded samples of
        /// <paramref name="samples"/> inside [<paramref name="afterUT"/>, <paramref name="untilUT"/>]
        /// (a window no wider than <see cref="MaxVelocitySampleSpanSeconds"/>), robust to a bad
        /// sample. A section's own first and last samples (at <paramref name="sectionStartUT"/> /
        /// <paramref name="sectionEndUT"/>) are left out while two others remain: in the recorded
        /// saves checked (todo ROUTE-STATION-SPEED-CHECK-FALSE-MOVED: the Mun and Duna depots of
        /// interbody-route-recorded, the docked stack of bdock-relative-recorded) those were the
        /// samples whose position sat a physics frame off their UT. Up to <see cref="MaxVelocitySamples"/> usable samples (distinct UTs, a position
        /// from <paramref name="position"/>), spread evenly over the window, give one reading per
        /// pair of them: the pair's coasting velocity (<see cref="TryCoastingVelocity"/>) at its
        /// sample nearer <paramref name="ut"/>, carried to <paramref name="ut"/> on its conic. The
        /// reading closest to all the others is kept when at least half of the readings lie
        /// within <see cref="VelocityPairAgreementMetersPerSecond"/> of it, and the velocity is
        /// the mean of those weighted by the square of their span (a position error of e metres
        /// reads as e / span m/s, so wide pairs decide); else the samples disagree and there is
        /// no velocity (the distance alone decides, never a false "moved"). Recorded positions
        /// carry real sub-metre noise (a turning ship's reference point moves) and a finite
        /// difference over a fraction of a second turns that into m/s, so no single short pair is
        /// trusted. Pure.
        /// </summary>
        internal static bool TryRobustSampleVelocity(
            List<TrajectoryPoint> samples, double sectionStartUT, double sectionEndUT,
            double ut, double afterUT, double untilUT,
            in BodyRotation body, SamplePosition position, out Vector3d velocity)
        {
            velocity = new Vector3d(double.NaN, double.NaN, double.NaN);
            if (samples == null || samples.Count < 2 || position == null || !IsFinite(ut)
                || !IsFinite(afterUT) || !IsFinite(untilUT)
                || !TrajectoryMath.BoundaryFrame.IsUsable(body))
                return false;

            // The usable samples in the window, by UT, one per UT; the section's own first and
            // last samples only when fewer than two others are left.
            List<KeyValuePair<double, Vector3d>> distinct =
                CollectWindowSamples(samples, sectionStartUT, sectionEndUT, afterUT, untilUT, position, true);
            if (distinct.Count < 2)
                distinct = CollectWindowSamples(samples, sectionStartUT, sectionEndUT, afterUT, untilUT, position, false);
            // The lowest recorder density takes a sample every 8 s, so the window can hold one alone.
            if (distinct.Count == 1)
                distinct = CollectWindowSamples(samples, sectionStartUT, sectionEndUT,
                    ut - SparseWindows * (ut - afterUT), ut + SparseWindows * (untilUT - ut), position, false);
            if (distinct.Count < 2)
                return false;
            var picked = new List<KeyValuePair<double, Vector3d>>(MaxVelocitySamples);
            if (distinct.Count <= MaxVelocitySamples)
            {
                picked.AddRange(distinct);
            }
            else
            {
                for (int k = 0; k < MaxVelocitySamples; k++)
                    picked.Add(distinct[(int)Math.Round(k * (distinct.Count - 1) / (double)(MaxVelocitySamples - 1))]);
            }

            double mu = body.GravParameter;
            var readings = new List<Vector3d>();
            var weights = new List<double>();
            for (int i = 0; i < picked.Count; i++)
            {
                for (int j = i + 1; j < picked.Count; j++)
                {
                    KeyValuePair<double, Vector3d> a = picked[i];
                    KeyValuePair<double, Vector3d> b = picked[j];
                    KeyValuePair<double, Vector3d> near = Math.Abs(a.Key - ut) <= Math.Abs(b.Key - ut) ? a : b;
                    if (!TryCoastingVelocity(a.Value, a.Key, b.Value, b.Key, near.Key, mu, out Vector3d vNear)
                        || !TryCarryOnConic(near.Value, vNear, near.Key, ut, mu, out Vector3d carried))
                        continue;
                    double span = b.Key - a.Key;
                    readings.Add(carried);
                    weights.Add(span * span);
                }
            }
            if (readings.Count == 0)
                return false;
            if (readings.Count == 1)
            {
                velocity = readings[0];
                return true;
            }

            int best = -1;
            double bestSum = double.PositiveInfinity;
            for (int i = 0; i < readings.Count; i++)
            {
                double sum = 0.0;
                for (int j = 0; j < readings.Count; j++)
                    sum += Distance(readings[i], readings[j]);
                if (sum < bestSum)
                {
                    bestSum = sum;
                    best = i;
                }
            }
            int agreeing = 0;
            double wsum = 0.0, mx = 0.0, my = 0.0, mz = 0.0;
            for (int j = 0; j < readings.Count; j++)
            {
                if (!(Distance(readings[best], readings[j]) <= VelocityPairAgreementMetersPerSecond))
                    continue;
                agreeing++;
                double w = weights[j];
                wsum += w;
                mx += w * readings[j].x; my += w * readings[j].y; mz += w * readings[j].z;
            }
            // At least half the readings, and never one alone against another.
            if (agreeing < 2 || 2 * agreeing < readings.Count || !(wsum > 0.0))
                return false;
            velocity = new Vector3d(mx / wsum, my / wsum, mz / wsum);
            return IsFinite(velocity.x) && IsFinite(velocity.y) && IsFinite(velocity.z);
        }

        /// <summary>How close (s) to its section's start or end a sample counts as that
        /// boundary's sample.</summary>
        internal const double SectionBoundarySampleSeconds = 1e-6;

        private static List<KeyValuePair<double, Vector3d>> CollectWindowSamples(
            List<TrajectoryPoint> samples, double sectionStartUT, double sectionEndUT,
            double afterUT, double untilUT, SamplePosition position, bool skipBoundary)
        {
            var usable = new List<KeyValuePair<double, Vector3d>>();
            for (int k = 0; k < samples.Count; k++)
            {
                TrajectoryPoint s = samples[k];
                if (!IsFinite(s.ut) || s.ut < afterUT || s.ut > untilUT)
                    continue;
                if (skipBoundary
                    && (Math.Abs(s.ut - sectionStartUT) <= SectionBoundarySampleSeconds
                        || Math.Abs(s.ut - sectionEndUT) <= SectionBoundarySampleSeconds))
                    continue;
                if (!position(s, out Vector3d p) || !IsFinite(p.x) || !IsFinite(p.y) || !IsFinite(p.z))
                    continue;
                usable.Add(new KeyValuePair<double, Vector3d>(s.ut, p));
            }
            usable.Sort((x, y) => x.Key.CompareTo(y.Key));
            var distinct = new List<KeyValuePair<double, Vector3d>>(usable.Count);
            for (int k = 0; k < usable.Count; k++)
            {
                if (distinct.Count == 0 || distinct[distinct.Count - 1].Key != usable[k].Key)
                    distinct.Add(usable[k]);
            }
            return distinct;
        }

        private static double Distance(Vector3d a, Vector3d b)
        {
            double dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>The velocity at <paramref name="toUT"/> of a body coasting under the
        /// point-mass gravity <paramref name="gravParameter"/> from position
        /// <paramref name="position"/> and velocity <paramref name="velocity"/> at
        /// <paramref name="fromUT"/> (one inertial frame). Identity when the two instants are
        /// equal. False for a state that defines no conic. Pure.</summary>
        internal static bool TryCarryOnConic(
            Vector3d position, Vector3d velocity, double fromUT, double toUT, double gravParameter,
            out Vector3d carried)
        {
            carried = new Vector3d(double.NaN, double.NaN, double.NaN);
            if (!IsFinite(fromUT) || !IsFinite(toUT))
                return false;
            if (fromUT == toUT)
            {
                carried = velocity;
                return IsFinite(carried.x) && IsFinite(carried.y) && IsFinite(carried.z);
            }
            if (!TwoBodyOrbit.TryCreate(position, velocity, gravParameter, fromUT, out TwoBodyOrbit orbit))
                return false;
            orbit.GetStateAtUT(toUT, out _, out carried);
            return IsFinite(carried.x) && IsFinite(carried.y) && IsFinite(carried.z);
        }

        // The velocity at `ut` of the checkpoint conic picked at `pickUT` (stored frame), on `body`.
        private static bool TryConicVelocityAt(
            List<OrbitSegment> checkpoints, double pickUT, double ut, in BodyRotation body, out Vector3d velocity)
        {
            velocity = new Vector3d(double.NaN, double.NaN, double.NaN);
            if (checkpoints == null
                || !TrajectoryMath.TryPickOrbitSegmentForBoundaryUT(checkpoints, pickUT, out OrbitSegment seg)
                || !string.Equals(seg.bodyName, body.BodyName, StringComparison.Ordinal)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, body.GravParameter, out TwoBodyOrbit orbit))
                return false;
            orbit.GetStateAtUT(ut, out _, out velocity);
            return IsFinite(velocity.x) && IsFinite(velocity.y) && IsFinite(velocity.z);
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
