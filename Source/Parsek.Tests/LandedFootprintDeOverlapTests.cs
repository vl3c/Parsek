using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The landed de-overlap of the Space Center and the Tracking Station keeps two ships apart by
    /// the ground they cover, not only 15 m from root part to root part (todo
    /// SPAWN-AT-SPACE-CENTER-FIXED-GAP). The plane is the stock Mallard of the committed fixture
    /// <c>mallard-splashed</c>: its root is the cockpit, and it reaches 24 m behind it.
    /// </summary>
    [Collection("Sequential")]
    public class LandedFootprintDeOverlapTests : IDisposable
    {
        private const double R = 600000.0;
        private const double MinSep = SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters;

        public LandedFootprintDeOverlapTests() { ParsekLog.ResetTestOverrides(); ParsekLog.SuppressLogging = true; }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ConfigNode Mallard()
        {
            ConfigNode save = ConfigNode.Load(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "harness", "fixtures", "saves", "mallard-splashed", "persistent.sfs"));
            return save.GetNodes("GAME").DefaultIfEmpty(save).First().GetNode("FLIGHTSTATE").GetNodes("VESSEL")
                .First(v => v.GetValue("name") == "Mallard");
        }

        private static double D(ConfigNode n, string key) => double.Parse(n.GetValue(key), CultureInfo.InvariantCulture);

        private static Quaternion Rot(ConfigNode n)
        {
            Assert.True(GhostVisualBuilder.TryParseQuaternion(n.GetValue("rot"), out Quaternion q));
            return q;
        }

        /// <summary>The recorded plane, landed, in the attitude the fixture's plane lies in.</summary>
        private static Recording Landed(ConfigNode plane) => new Recording
        {
            RecordingId = "rec-plane", VesselName = "Mallard", VesselSnapshot = plane,
            TerminalStateValue = TerminalState.Landed,
            Points = { new TrajectoryPoint { ut = 1.0, bodyName = "Kerbin", rotation = Rot(plane) } },
        };

        /// <summary>The same plane as the unloaded vessel stock keeps of it.</summary>
        private static ProtoVessel Standing(ConfigNode plane, double lat, double lon)
        {
            var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.latitude = lat;
            pv.longitude = lon;
            pv.rotation = Rot(plane);
            pv.protoPartSnapshots = new List<ProtoPartSnapshot>();
            foreach (ConfigNode part in plane.GetNodes("PART"))
            {
                var pps = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
                pps.partName = part.GetValue("name");
                string[] p = part.GetValue("position").Split(',');
                pps.position = new Vector3d(double.Parse(p[0], CultureInfo.InvariantCulture),
                    double.Parse(p[1], CultureInfo.InvariantCulture), double.Parse(p[2], CultureInfo.InvariantCulture));
                pv.protoPartSnapshots.Add(pps);
            }
            return pv;
        }

        private static (double lat, double lon) Offset(double lat, double lon, double east, double north)
        {
            double perDegree = Math.PI * R / 180.0;
            return (lat + north / perDegree, lon + east / (perDegree * Math.Cos(lat * Math.PI / 180.0)));
        }

        /// <summary>One plane comes back at the fixture's spot; the other stands along or across the
        /// first one's length, <paramref name="ahead"/> and <paramref name="right"/> metres off.</summary>
        private static SpawnCollisionDetector.DeOverlapResult BringBack(double ahead, double right, bool bySize,
            out LandedFootprint spawn, out LandedSpot other, out double lat, out double lon)
        {
            ConfigNode plane = Mallard();
            lat = D(plane, "lat");
            lon = D(plane, "lon");
            Recording rec = Landed(plane);
            spawn = VesselSpawner.ResolveSpawnFootprint(rec, plane, rec.Points[0], lat, lon);
            Assert.True(spawn.Known);
            // The nose is the root's local +Y.
            LandedFootprint nose = SpawnCollisionDetector.BuildLandedFootprint(
                new Bounds(new Vector3(0f, 1f, 0f), Vector3.zero), Rot(plane), lat, lon);
            double e = nose.CenterEast, n = nose.CenterNorth;
            (double lat, double lon) at = Offset(lat, lon, ahead * e + right * n, ahead * n - right * e);
            LandedFootprint standing = VesselSpawner.ReadStandingFootprint(
                Standing(plane, at.lat, at.lon), at.lat, at.lon, lat, lon, R, spawn);
            Assert.True(standing.Known);
            other = new LandedSpot(at.lat, at.lon, standing);
            return SpawnCollisionDetector.ComputeDeOverlappedLandedSpawn(
                lat, lon, new List<LandedSpot> { other }, MinSep, R, bySize ? spawn : default);
        }

        [Fact]
        public void TheMallardsFootprint_IsAsLongAsThePlane_AndMostlyBehindItsCockpit()
        {
            BringBack(100, 0, true, out LandedFootprint f, out _, out _, out _);
            double length = 2.0 * new[]
            {
                Math.Sqrt(f.Edge1East * f.Edge1East + f.Edge1North * f.Edge1North),
                Math.Sqrt(f.Edge2East * f.Edge2East + f.Edge2North * f.Edge2North),
                Math.Sqrt(f.Edge3East * f.Edge3East + f.Edge3North * f.Edge3North),
            }.Max();
            Assert.InRange(length, 25.0, 35.0);
            Assert.InRange(Math.Sqrt(f.CenterEast * f.CenterEast + f.CenterNorth * f.CenterNorth), 7.0, 14.0);
        }

        [Theory]
        [InlineData(-20.0)] // the standing plane is behind: its nose is in our fuselage
        [InlineData(20.0)]  // ahead: its tail is over our cockpit
        public void TwoPlanesInLine_StandClearOfEachOther(double ahead)
        {
            // The fixed gap alone calls the spot free.
            Assert.False(BringBack(ahead, 0, false, out _, out _, out _, out _).Nudged);

            var r = BringBack(ahead, 0, true, out LandedFootprint spawn, out LandedSpot other, out double lat, out double lon);

            Assert.True(r.Nudged && r.NudgedForSize && !r.Exhausted);
            Assert.InRange(r.NudgeMeters, 15.0, 60.0);
            double perDegree = Math.PI * R / 180.0;
            Assert.False(SpawnCollisionDetector.LandedFootprintsOverlap(spawn, other.Footprint,
                (other.Lon - r.Longitude) * perDegree * Math.Cos(lat * Math.PI / 180.0),
                (other.Lat - r.Latitude) * perDegree, 4.9));
        }

        [Theory]
        [InlineData(0.0, 40.0)]  // wing beside wing, both on the ground they were recorded on
        [InlineData(0.0, -40.0)]
        [InlineData(45.0, 0.0)]  // nose to tail
        [InlineData(-45.0, 0.0)]
        public void TwoPlanesParkedApart_StayWhereTheyLanded(double ahead, double right)
        {
            var r = BringBack(ahead, right, true, out _, out _, out double lat, out double lon);
            Assert.False(r.Nudged);
            Assert.Equal(lat, r.Latitude);
            Assert.Equal(lon, r.Longitude);
        }

        [Fact]
        public void ATallRocketStandingUpright_CoversOnlyItsWidth()
        {
            // At lat 0, lon 0 the spot's up is the body's +x: a stack along the root's y, turned onto it.
            float h = (float)Math.Sqrt(0.5);
            var upright = new Quaternion(0f, 0f, -h, h);
            var stack = new Bounds(new Vector3(0f, -15f, 0f), new Vector3(2.5f, 32f, 2.5f));
            LandedFootprint f = SpawnCollisionDetector.BuildLandedFootprint(stack, upright, 0.0, 0.0);
            Assert.True(f.Known);
            Assert.InRange(f.Reach, 1.0, 4.0);
            Assert.False(SpawnCollisionDetector.LandedFootprintsOverlap(f, f, 16.0, 0.0,
                SpawnCollisionDetector.LandedFootprintMarginMeters));
        }

        [Fact]
        public void AnUnknownSizeLeavesTheFixedGapAlone()
        {
            Assert.False(SpawnCollisionDetector.BuildLandedFootprint(
                new Bounds(Vector3.zero, Vector3.one), null, 0.0, 0.0).Known);
            Assert.False(VesselSpawner.ResolveSpawnFootprint(new Recording(), null, null, 0.0, 0.0).Known);
            BringBack(20, 0, true, out LandedFootprint known, out _, out double lat, out double lon);
            Assert.False(SpawnCollisionDetector.LandedFootprintsOverlap(known, default, 1.0, 0.0, 5.0));
            // A vessel a kilometre off is never sized.
            (double lat, double lon) far = Offset(lat, lon, 1000.0, 0.0);
            Assert.False(VesselSpawner.ReadStandingFootprint(
                Standing(Mallard(), far.lat, far.lon), far.lat, far.lon, lat, lon, R, known).Known);
        }

        [Fact]
        public void AnExemptionReachesAsFarAsTheTwoShipsCanMeet()
        {
            BringBack(20, 0, true, out LandedFootprint plane, out _, out _, out _);
            Assert.Equal(MinSep, VesselSpawner.ExemptionRange(MinSep, plane, default));
            Assert.InRange(VesselSpawner.ExemptionRange(MinSep, plane, plane), 50.0, 110.0);
            Assert.True(double.IsNaN(VesselSpawner.ExemptionRange(double.NaN, plane, plane)));
        }
    }
}
