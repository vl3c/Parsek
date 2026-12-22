using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.InGameTests.Spikes;
using Xunit;

namespace Parsek.Tests.Spikes
{
    // Spike branch only. The geometry S4b writes into the stock fields: checked by composing the
    // two decompiled stock formulas again, never against the production result itself.
    public class SpikeS4MathTests
    {
        private static readonly Vector3d Up = new Vector3d(0, 1, 0);
        // About the stock KSC values: the exact ones come from S4a's dump.
        private static readonly Vector3d Radial = new Vector3d(157000, -1000, -570000);
        private const double CityAngle = -15.0, DecalAngle = 20.0;

        private static double Gap(Vector3d a, Vector3d b) => SpikeS4Math.Length(a - b);

        // PQSCity.Orientate: where a point of the city model ends up in planet axes.
        private static Vector3d CityPoint(Vector3d radial, double finalAngle, double offset, Vector3d model)
            => (SpikeMat3.FromTo(Up, radial) * SpikeMat3.Yaw(finalAngle)).Mul(model)
               + SpikeS4Math.Unit(radial) * (600000.0 + offset);

        // PQSMod_MapDecalTangent.OnSetup: the decal-frame coordinates of a planet direction.
        private static Vector3d DecalLookup(Vector3d position, double angle, Vector3d direction)
            => (SpikeMat3.Yaw(angle) * SpikeMat3.FromTo(position, Up)).Mul(direction);

        public static IEnumerable<object[]> Targets() => new[]
        {
            new object[] { -0.074, 106.7 }, new object[] { -0.074, 18.8 }, new object[] { -0.074, -162.3 },
            new object[] { 21.5, 40.0 }, new object[] { -48.0, 179.9 },
        };

        [Theory]
        [MemberData(nameof(Targets))]
        public void City_MovesAsOneRigidBody(double lat, double lon)
        {
            var site = new SpikeSite(1, lat, lon, 500.0);
            SpikeMat3 q = SpikeS4Math.SiteRotation(SpikeS4Math.Stock, site);
            SpikePlacement p = SpikeS4Math.PlaceCity(q, 434.0, Radial, 0.0, CityAngle, Up);
            Assert.InRange(p.CityTilt, 0.0, 1e-4);
            Assert.Equal(434.0, p.CityRadiusOffset);
            foreach (var model in new[] { new Vector3d(400, 0, 0), new Vector3d(0, 0, -900), new Vector3d(-2000, 100, 50) })
            {
                Vector3d want = q.Mul(CityPoint(Radial, CityAngle, 0.0, model)) + q.Mul(SpikeS4Math.Unit(Radial)) * 434.0;
                Assert.InRange(Gap(want, CityPoint(p.CityRadial, p.CityFinalAngle, p.CityRadiusOffset, model)), 0.0, 1e-3);
            }
        }

        [Theory]
        [MemberData(nameof(Targets))]
        public void Decal_ShowsTheSamePixelsAtTheMovedPoint(double lat, double lon)
        {
            var site = new SpikeSite(1, lat, lon, 500.0);
            SpikeMat3 q = SpikeS4Math.SiteRotation(SpikeS4Math.Stock, site);
            SpikeDecalPlacement p = SpikeS4Math.PlaceDecal(q, 434.0, Radial, DecalAngle, 64.8);
            Assert.InRange(p.Tilt, 0.0, 1e-4);
            Assert.Equal(498.8, p.AbsoluteOffset, 9);
            foreach (var d in new[] { SpikeS4Math.Direction(-0.0972, -74.5575), SpikeS4Math.Direction(-0.6, -75.1) })
                Assert.InRange(Gap(DecalLookup(Radial, DecalAngle, d), DecalLookup(p.Position, p.Angle, q.Mul(d))), 0.0, 1e-9);
        }

        [Fact]
        public void AlongAParallel_TheTwoAnglesTurnOppositeWays()
        {
            SpikeSite site = SpikeS4Math.ProvisionalSites[1];
            double dLon = site.Longitude - SpikeS4Math.AnchorLongitude;
            SpikeMat3 q = SpikeS4Math.SiteRotation(SpikeS4Math.Stock, site);
            double city = SpikeS4Math.PlaceCity(q, 0, Radial, 0, CityAngle, Up).CityFinalAngle;
            double decal = SpikeS4Math.PlaceDecal(q, 0, Radial, DecalAngle, 0).Angle;
            Assert.InRange(SpikeS4Math.WrapLon(city - (CityAngle - dLon)), -1e-6, 1e-6);
            Assert.InRange(SpikeS4Math.WrapLon(decal - (DecalAngle + dLon)), -1e-6, 1e-6);
        }

        [Fact]
        public void Direction_MatchesTheStockRadialAndRoundTrips()
        {
            SpikeS4Math.LatLon(Radial, out double lat, out double lon);
            Assert.InRange(lon, -74.7, -74.5);
            Assert.InRange(lat, -0.11, -0.08);
            SpikeS4Math.LatLon(SpikeS4Math.Direction(12.5, -161.25), out lat, out lon);
            Assert.Equal(12.5, lat, 9);
            Assert.Equal(-161.25, lon, 9);
        }

        [Fact]
        public void SiteRotation_KeepsLatitudesAndShiftsLongitudes()
        {
            SpikeSite site = SpikeS4Math.ProvisionalSites[0];
            SpikeMat3 q = SpikeS4Math.SiteRotation(SpikeS4Math.Stock, site);
            SpikeS4Math.MovePoint(q, -0.0972, -74.5575, out double lat, out double lon);
            Assert.Equal(-0.0972, lat, 9);
            Assert.Equal(-74.5575 + (106.7 + 74.64), lon, 9);
        }

        [Theory]
        [MemberData(nameof(Targets))]
        public void Quaternion_IsTheSameRotation(double lat, double lon)
        {
            SpikeMat3 m = SpikeS4Math.SiteRotation(SpikeS4Math.Stock, new SpikeSite(1, lat, lon, 0));
            double[] q = m.ToQuaternion();
            Assert.Equal(1.0, q.Sum(c => c * c), 9);
            var v = new Vector3d(1, 2, 3);
            var u = new Vector3d(q[0], q[1], q[2]);
            Vector3d t = SpikeS4Math.CrossOf(u, v) * 2.0;
            Vector3d rotated = v + t * q[3] + SpikeS4Math.CrossOf(u, t);
            Assert.InRange(Gap(rotated, m.Mul(v)), 0.0, 1e-9);
        }

        [Fact]
        public void ParseSites_DefaultsToTheProvisionalThree_AndRejectsNonsense()
        {
            Assert.Same(SpikeS4Math.ProvisionalSites, SpikeS4Math.ParseSites(null));
            Assert.Same(SpikeS4Math.ProvisionalSites, SpikeS4Math.ParseSites(" "));
            SpikeSite[] s = SpikeS4Math.ParseSites("-0.074,106.71,137.5; 1.5,-20,300");
            Assert.Equal(2, s.Length);
            Assert.Equal("site2", s[1].Label);
            Assert.Equal(137.5, s[0].GroundHeight);
            Assert.Throws<FormatException>(() => SpikeS4Math.ParseSites("1,2"));
            Assert.Throws<FormatException>(() => SpikeS4Math.ParseSites("1,200,5"));
        }

        [Fact]
        public void FixedPoints_AreTwentyDistinctPoints_ForOneSiteOrThree()
        {
            foreach (var sites in new[] { SpikeS4Math.ProvisionalSites, new[] { SpikeS4Math.ProvisionalSites[0] } })
            {
                List<double[]> p = SpikeS4Math.FixedPoints(sites);
                Assert.Equal(20, p.Count);
                Assert.Equal(20, p.Select(x => x[0].ToString("R") + "," + x[1].ToString("R")).Distinct().Count());
                Assert.All(p, x => Assert.InRange(x[1], -180.0, 180.0));
            }
        }

        [Fact]
        public void Recovery_FollowsTheStockDistanceFormula()
        {
            Assert.Equal(0.98, SpikeS4Math.RecoveryFactor(0, 600000), 9);
            Assert.Equal(0.10, SpikeS4Math.RecoveryFactor(Math.PI * 600000, 600000), 9);
            Assert.InRange(SpikeS4Math.RecoveryFactor(1000, 600000), 0.979, 0.98);
            Assert.Equal(Math.PI * 600000 / 180.0, SpikeS4Math.SurfaceDistance(0, 10, 0, 11, 600000), 3);
        }

        [Fact]
        public void Check_LineAndVerdicts()
        {
            Assert.Equal("CHECK s4b.x PASS label=site1 measured=[1 ms] limit=[<= 2 ms] note=[a b]",
                SpikeCheck.FormatLine("s4b.x", SpikeVerdict.Pass, "site1", "1 ms", "<= 2 ms", "a\nb"));
            Assert.Equal(SpikeVerdict.Fail, SpikeCheck.AtMost(2.1, 2));
            Assert.Equal(SpikeVerdict.NotMeasured, SpikeCheck.AtMost(double.NaN, 2));
        }

        [Fact]
        public void BitComparison_SeesTheLastBit()
        {
            double a = 64.8, b = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(a) + 1);
            Assert.Equal(1, SpikeCheck.CountBitDifferences(new[] { a, 1.0 }, new[] { b, 1.0 }, out double gap));
            Assert.InRange(gap, 1e-16, 1e-12);
            Assert.Equal(0, SpikeCheck.CountBitDifferences(new[] { a }, new[] { a }, out _));
            Assert.Equal(-1, SpikeCheck.CountBitDifferences(new[] { a }, new double[0], out _));
        }

        [Fact]
        public void Percentile_And_Mean()
        {
            double[] v = Enumerable.Range(1, 101).Select(i => (double)i).ToArray();
            Assert.Equal(100.0, SpikeCheck.Percentile(v, 0.99), 9);
            Assert.Equal(51.0, SpikeCheck.Mean(v), 9);
            Assert.True(double.IsNaN(SpikeCheck.Percentile(new double[0], 0.5)));
        }

        [Theory]
        [InlineData("MeshRenderer", false, true)]
        [InlineData("BoxCollider", false, true)]
        [InlineData("BoxCollider", true, false)]
        [InlineData("DestructibleBuilding", false, false)]
        [InlineData("CollisionEventsHandler", false, false)]
        [InlineData("SomeModBehaviour", false, false)]
        [InlineData("Rigidbody", false, false)]
        [InlineData(null, false, false)]
        public void Copy_KeepsOnlyShapeAndSolid(string type, bool trigger, bool keep)
            => Assert.Equal(keep, SpikeS5Policy.Keep(type, trigger));

        [Fact]
        public void HeightPoints_FiftyPerSite_CentreAt24_AndDigestSeesOneBit()
        {
            SpikeSite site = SpikeS4Math.ProvisionalSites[2];
            List<double[]> p = SpikeS5Policy.HeightPoints(site, 600000);
            Assert.Equal(50, p.Count);
            Assert.Equal(site.Latitude, p[24][0], 9);
            Assert.Equal(site.Longitude, p[24][1], 9);
            double b = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(2.0) + 1);
            Assert.NotEqual(SpikeS5Policy.Digest(new[] { 1.0, 2.0 }), SpikeS5Policy.Digest(new[] { 1.0, b }));
            Assert.Equal(SpikeS5Policy.Digest(new[] { 1.0, 2.0 }), SpikeS5Policy.Digest(new[] { 1.0, 2.0 }));
        }

        [Theory]
        [InlineData("LaunchPad", true)]
        [InlineData("KSC_LaunchPad_Platform", true)]
        [InlineData("Runway", true)]
        [InlineData("", false)]
        [InlineData("Desert_Launch_Site", false)]
        public void KscNames(string landedAt, bool ksc) => Assert.Equal(ksc, SpikeS5Policy.IsKscName(landedAt));
    }
}
