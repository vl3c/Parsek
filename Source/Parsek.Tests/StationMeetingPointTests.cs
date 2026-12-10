using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    // The meeting point of a looped station dock (todo LOOPED-DOCK-LIVE-STATION, plan 2.1 / 4.1):
    // the station's recorded position at the recorded instant E, in the stored element frame.
    public class StationMeetingPointTests
    {
        internal const double KerbinRadius = 600000.0;
        internal const double KerbinMu = 3.5316e12;
        internal const double KerbinRotationPeriod = 21549.425;

        internal static BodyRotation Kerbin => new BodyRotation
        {
            BodyName = "Kerbin",
            Radius = KerbinRadius,
            GravParameter = KerbinMu,
            RotationPeriod = KerbinRotationPeriod,
            InitialRotationDeg = 90.0,
            Rotates = true,
        };

        internal static BodyRotation? Bodies(string name) => name == "Kerbin" ? Kerbin : (BodyRotation?)null;

        private static double Dist(Vector3d a, Vector3d b)
        {
            double dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static Quaternion Unit(float x, float y, float z, float w)
            => TrajectoryMath.PureNormalize(new Quaternion(x, y, z, w));

        private static TrajectoryPoint Sample(double ut, double lat, double lon, double alt, Quaternion rot)
            => new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = alt, rotation = rot, bodyName = "Kerbin" };

        [Fact]
        public void BodyFixedToInertial_UsesRotationAtRecordedInstant()
        {
            BodyRotation body = Kerbin;
            Vector3d at1000 = StationMeetingPointMath.BodyFixedToStoredInertial(1.5, -74.5, 100000.0, body, 1000.0);
            Vector3d at4000 = StationMeetingPointMath.BodyFixedToStoredInertial(1.5, -74.5, 100000.0, body, 4000.0);

            // A second instant gives a different inertial point: the body turned under it.
            Assert.True(Dist(at1000, at4000) > 1000.0);

            // The same-instant rule: inertial longitude = body-fixed longitude + rotationAngle(ut).
            double rot1000 = 90.0 + 360.0 * 1000.0 / KerbinRotationPeriod;
            Vector3d expected = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(1.5, -74.5 + rot1000, 100000.0, KerbinRadius);
            Assert.True(Dist(expected, at1000) < 1e-6);

            // And BoundaryFrame lowers it back to the same body-fixed point at the same instant.
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                at4000, body, 4000.0, out double lat, out double lon, out double alt));
            Assert.Equal(1.5, lat, 9);
            Assert.Equal(-74.5, lon, 9);
            Assert.Equal(100000.0, alt, 5);
        }

        [Fact]
        public void BodyLocalPosition_RoundTripsLatLonAlt()
        {
            Vector3d p = StationMeetingPointMath.BodyLocalPosition(12.25, -140.5, 81234.5, KerbinRadius);
            Assert.True(StationMeetingPointMath.TryBodyLocalToLatLonAlt(p, KerbinRadius,
                out double lat, out double lon, out double alt));
            Assert.Equal(12.25, lat, 9);
            Assert.Equal(-140.5, lon, 9);
            Assert.Equal(81234.5, alt, 5);
            // Stock's GetRelSurfaceNVector layout: north on +y, lon 90 on +z.
            Vector3d north = StationMeetingPointMath.BodyLocalPosition(90.0, 0.0, 0.0, KerbinRadius);
            Assert.Equal(KerbinRadius, north.y, 6);
            Vector3d east = StationMeetingPointMath.BodyLocalPosition(0.0, 90.0, 0.0, KerbinRadius);
            Assert.Equal(KerbinRadius, east.z, 6);
        }

        // The station is authored first (position + attitude), the chaser placed against it the
        // way the recorder writes a Relative section: anchor-local offset Inverse(A) * (chaser -
        // station), anchor-local rotation Inverse(A) * F, shadow = the chaser's body-fixed sample.
        private static TrackSection AuthorRelativeSection(
            double ut, double stLat, double stLon, double stAlt,
            Quaternion anchorAttitude, Quaternion chaserAttitude, Vector3 anchorLocalOffset)
        {
            Vector3d station = StationMeetingPointMath.BodyLocalPosition(stLat, stLon, stAlt, KerbinRadius);
            Vector3 bodyOffset = TrajectoryMath.PureRotateVector(anchorAttitude, anchorLocalOffset);
            var chaser = new Vector3d(station.x + bodyOffset.x, station.y + bodyOffset.y, station.z + bodyOffset.z);
            Assert.True(StationMeetingPointMath.TryBodyLocalToLatLonAlt(chaser, KerbinRadius,
                out double cLat, out double cLon, out double cAlt));
            Quaternion localRot = TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(anchorAttitude), chaserAttitude);
            return new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = ut,
                endUT = ut + 10.0,
                anchorVesselId = 999,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = ut, latitude = anchorLocalOffset.x, longitude = anchorLocalOffset.y,
                        altitude = anchorLocalOffset.z, rotation = localRot, bodyName = "Kerbin"
                    }
                },
                bodyFixedFrames = new List<TrajectoryPoint> { Sample(ut, cLat, cLon, cAlt, chaserAttitude) },
            };
        }

        [Fact]
        public void FromRelativeSection_RecoversAnchorPosition()
        {
            Quaternion a = Unit(0.1f, 0.7f, -0.2f, 0.6f);
            Quaternion f = Unit(-0.3f, 0.2f, 0.5f, 0.75f);
            var offset = new Vector3(120f, -40f, 300f);
            TrackSection sec = AuthorRelativeSection(5000.0, 0.3, -74.5, 120000.0, a, f, offset);

            Assert.True(StationMeetingPointMath.TryFromRelativeSection(sec, 5000.0, false, Bodies, out StationMeetingPoint mp));

            Assert.Equal(StationMeetingSource.RelativeSection, mp.Source);
            Assert.Equal(5000.0, mp.UT);
            Assert.Equal("Kerbin", mp.BodyName);
            Vector3d expected = StationMeetingPointMath.BodyFixedToStoredInertial(0.3, -74.5, 120000.0, Kerbin, 5000.0);
            Assert.True(Dist(expected, mp.Inertial) < 1e-3,
                "station recovered within 1 mm, got " + Dist(expected, mp.Inertial));
            // A wrong attitude composition (anchor taken as the chaser's) misses by metres.
            Vector3d chaserInertial = StationMeetingPointMath.BodyFixedToStoredInertial(
                sec.bodyFixedFrames[0].latitude, sec.bodyFixedFrames[0].longitude,
                sec.bodyFixedFrames[0].altitude, Kerbin, 5000.0);
            Assert.True(Dist(chaserInertial, mp.Inertial) > 300.0);
        }

        [Fact]
        public void FromRelativeSection_OwnerIsStation_ReadsShadowItself()
        {
            Quaternion a = Unit(0f, 0f, 0f, 1f);
            TrackSection sec = AuthorRelativeSection(5000.0, 0.3, -74.5, 120000.0, a, a, new Vector3(50f, 0f, 0f));
            TrajectoryPoint s = sec.bodyFixedFrames[0];

            Assert.True(StationMeetingPointMath.TryFromRelativeSection(sec, 0.0, true, Bodies, out StationMeetingPoint mp));

            Assert.Equal(StationMeetingSource.RelativeSectionOwner, mp.Source);
            Vector3d expected = StationMeetingPointMath.BodyFixedToStoredInertial(s.latitude, s.longitude, s.altitude, Kerbin, 5000.0);
            Assert.True(Dist(expected, mp.Inertial) < 1e-6);
        }

        [Fact]
        public void FromRelativeSection_NotRelativeOrUnknownBody_False()
        {
            Quaternion a = Unit(0f, 0f, 0f, 1f);
            TrackSection sec = AuthorRelativeSection(5000.0, 0.3, -74.5, 120000.0, a, a, new Vector3(50f, 0f, 0f));
            sec.referenceFrame = ReferenceFrame.Absolute;
            Assert.False(StationMeetingPointMath.TryFromRelativeSection(sec, 0.0, false, Bodies, out _));
            sec.referenceFrame = ReferenceFrame.Relative;
            Assert.False(StationMeetingPointMath.TryFromRelativeSection(sec, 0.0, false, _ => null, out _));
            // Samples before the window start are skipped: none left.
            Assert.False(StationMeetingPointMath.TryFromRelativeSection(sec, 6000.0, false, Bodies, out _));
        }

        private static Recording ChaserWith(params TrackSection[] sections)
        {
            var rec = new Recording { RecordingId = "chaser", VesselPersistentId = 111 };
            rec.TrackSections.AddRange(sections);
            return rec;
        }

        private static TrackSection Absolute(double start, double end, params TrajectoryPoint[] pts)
            => new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = start,
                endUT = end,
                frames = new List<TrajectoryPoint>(pts),
            };

        [Fact]
        public void FromDockBranchPoint_UsesChaserPositionAtDockUT()
        {
            Quaternion id = Unit(0f, 0f, 0f, 1f);
            Recording chaser = ChaserWith(Absolute(100.0, 102.0,
                Sample(100.0, 0.5, 10.0, 100000.0, id),
                Sample(101.0, 0.5, 10.01, 100000.0, id),
                Sample(102.0, 0.5, 10.02, 100010.0, id)));

            // Exactly on a sample: that sample at its own instant.
            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, 102.0, Bodies, out StationMeetingPoint exact));
            Assert.Equal(StationMeetingSource.DockBranchPoint, exact.Source);
            Assert.Equal(102.0, exact.UT);
            Assert.Equal(0.5, exact.Latitude, 7);
            Assert.Equal(10.02, exact.Longitude, 7);
            Assert.Equal(100010.0, exact.Altitude, 3);

            // Between samples: both lifted at their own instants, interpolated in the stored frame.
            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, 101.5, Bodies, out StationMeetingPoint mid));
            Vector3d pa = StationMeetingPointMath.BodyFixedToStoredInertial(0.5, 10.01, 100000.0, Kerbin, 101.0);
            Vector3d pb = StationMeetingPointMath.BodyFixedToStoredInertial(0.5, 10.02, 100010.0, Kerbin, 102.0);
            var expected = new Vector3d((pa.x + pb.x) / 2, (pa.y + pb.y) / 2, (pa.z + pb.z) / 2);
            Assert.True(Dist(expected, mid.Inertial) < 1e-6);
            Assert.Equal(101.5, mid.UT);

            // Outside every section: no meeting point.
            Assert.False(StationMeetingPointMath.TryFromDockBranchPoint(chaser, 50.0, Bodies, out _));
            Assert.False(StationMeetingPointMath.TryFromDockBranchPoint(chaser, 110.0, Bodies, out _));
        }

        [Fact]
        public void FromDockBranchPoint_RelativeSectionAtDock_ReadsBodyFixedShadow()
        {
            Quaternion id = Unit(0f, 0f, 0f, 1f);
            var rel = new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 200.0,
                endUT = 210.0,
                anchorRecordingId = "station",
                // anchor-local metres in lat/lon/alt: would sit deep inside the planet if read as body-fixed
                frames = new List<TrajectoryPoint> { Sample(210.0, 3.0, -2.0, 5.0, id) },
                bodyFixedFrames = new List<TrajectoryPoint> { Sample(210.0, -1.25, 33.0, 95000.0, id) },
            };
            Recording chaser = ChaserWith(Absolute(100.0, 200.0, Sample(200.0, 0.0, 0.0, 90000.0, id)), rel);

            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, 210.0, Bodies, out StationMeetingPoint mp));
            Assert.Equal(-1.25, mp.Latitude, 7);
            Assert.Equal(33.0, mp.Longitude, 7);
            Assert.Equal(95000.0, mp.Altitude, 3);
        }

        [Fact]
        public void FromDockBranchPoint_OrbitalCheckpoint_ReadsConicInStoredFrame()
        {
            var seg = new OrbitSegment
            {
                startUT = 0.0, endUT = 5000.0, bodyName = "Kerbin",
                inclination = 3.0, eccentricity = 0.01, semiMajorAxis = 700000.0,
                longitudeOfAscendingNode = 40.0, argumentOfPeriapsis = 10.0,
                meanAnomalyAtEpoch = 0.2, epoch = 0.0,
            };
            var sec = new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = 0.0,
                endUT = 5000.0,
                checkpoints = new List<OrbitSegment> { seg },
            };
            Recording chaser = ChaserWith(sec);

            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(chaser, 1234.0, Bodies, out StationMeetingPoint mp));
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, KerbinMu, out TwoBodyOrbit orbit));
            Assert.True(Dist(orbit.GetPositionAtUT(1234.0), mp.Inertial) < 1e-3);
        }
    }
}
