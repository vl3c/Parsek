using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// The table of a leg's recorded instants and its circling orbits
    /// (docs/dev/plans/plan-route-catch-up-hop.md step G1): the reference sums for one-instant burns,
    /// each refusal, and the committed recorded flights, whose place P is checked against the
    /// recorded points themselves.
    /// </summary>
    [Collection("Sequential")]
    public class CirclingDepartureTests : IDisposable
    {
        internal const double KerbinMu = 3.5316e12, JoolMu = 2.82528e14;

        public CirclingDepartureTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        internal static double Lap(double sma, double mu) => 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / mu);

        internal static BodyRotation Jool => new BodyRotation
        {
            BodyName = "Jool", Radius = 6e6, GravParameter = JoolMu, RotationPeriod = 36000.0, Rotates = true,
        };

        internal static BodyOrbitLimits JoolLimits => new BodyOrbitLimits
        {
            BodyName = "Jool", Radius = 6e6, GravParameter = JoolMu, HasAtmosphere = true,
            AtmosphereDepth = 200000.0, SoiRadius = 2.4559852e9,
            Moons = new[] { new MoonBand { Name = "Laythe", PeriapsisRadius = 27184000.0, ApoapsisRadius = 27184000.0, SoiRadius = 3723645.8 } },
        };

        /// <summary>
        /// A departure in one place: the burn turns <paramref name="fromSpeed"/> into
        /// <paramref name="toSpeed"/> within 0.01 s, on a plane tilted <paramref name="tiltDeg"/>.
        /// </summary>
        internal static List<CirclingInstant> Burn(
            in BodyRotation body, double radius, double fromSpeed, double toSpeed, double burnUT, double tiltDeg = 0.0)
        {
            const int steps = 40;
            double tilt = tiltDeg * Math.PI / 180.0;
            var position = new Vector3d(radius, 0.0, 0.0);
            var along = new Vector3d(0.0, Math.Cos(tilt), Math.Sin(tilt));
            var burn = new List<CirclingInstant>();
            for (int i = 0; i <= steps; i++)
            {
                double ut = burnUT + 0.01 * i / steps;
                burn.Add(new CirclingInstant
                {
                    UT = ut, Position = position, Velocity = along * (fromSpeed + (toSpeed - fromSpeed) * i / steps),
                    BodyFixed = MeasuredOrbitStoredFrame.RotateAboutPolarAxis(
                        position, -TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, ut)),
                    LinkedToPrevious = i > 0,
                });
            }
            return burn;
        }

        internal static CirclingDeparture FromInstants(
            List<CirclingInstant> given, in BodyRotation body, in BodyOrbitLimits limits,
            double originPeriodSeconds, double spanSeconds, out CirclingRefusal refusal)
        {
            var table = new CirclingDeparture(body);
            foreach (CirclingInstant instant in given)
                table.Add(instant);
            return table.Finish(limits, originPeriodSeconds, spanSeconds, out refusal) ? table : null;
        }

        private static CirclingDeparture KerbinBurn(
            double altitude, double fromSpeed, double toSpeed, BodyOrbitLimits? limits = null, double tiltDeg = 0.0)
        {
            double radius = 600000.0 + altitude;
            CirclingDeparture table = FromInstants(
                Burn(StationMeetingPointTests.Kerbin, radius, fromSpeed, toSpeed, 5000.0, tiltDeg),
                StationMeetingPointTests.Kerbin, limits ?? StationLadderDirectCoastTests.Kerbin(), Lap(radius, KerbinMu), 5000.0,
                out CirclingRefusal why);
            Assert.True(table != null, why.ToString());
            return table;
        }

        private static void AssertOrbit(CirclingDeparture table, in CirclingPick p, double mu, Vector3d recordedPosition)
        {
            Assert.True(table.TryToOrbit(p, 3, out OrbitSegment orbit));
            Assert.Equal(p.AtUT, orbit.startUT);
            Assert.Equal(p.AtUT + 3 * p.LapSeconds, orbit.endUT, 9);
            Assert.Equal(0f, orbit.orbitalFrameRotation.w);
            Assert.True(Math.Abs(Lap(orbit.semiMajorAxis, mu) - p.LapSeconds) < 1e-5);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, mu, out TwoBodyOrbit flown));
            Assert.True((flown.GetPositionAtUT(p.AtUT) - recordedPosition).magnitude < 1.0);
            Assert.True((flown.GetPositionAtUT(orbit.endUT) - recordedPosition).magnitude < 1.0);
        }

        // ---- One-instant burns: the reference calculation's numbers ------------------------

        // radius of the burn, Station A's speed there, the transfer's, A's lap; the shortest and the
        // longest lap within 2% extra fuel; a lap the reference picked with its extra fuel.
        [Theory]
        [InlineData("Kerbin 100-250", 700000, 2246.1395453405958, 2352.3142835257499, 1958.1284360312443, 1901.0992330045053, 2363.2249380750427, 2180.856289, 0.0)]
        [InlineData("Kerbin 100-250", 700000, 2246.1395453405958, 2352.3142835257499, 1958.1284360312443, 1901.0992330045053, 2363.2249380750427, 1909.218134, 38.36)]
        [InlineData("Kerbin 250-100", 850000, 2038.3384236705554, 1937.1999981976765, 2620.1279675066535, 2223.3711257994873, 2701.157241509437, 2309.514030, 0.0)]
        [InlineData("Kerbin 100-1000", 700000, 2246.1395453405958, 2649.4016668951094, 1958.1284360312443, 1901.0992330045053, 4376.2474936489825, 3423.562257, 0.0)]
        [InlineData("Kerbin 100-101", 700000, 2246.1395453405958, 2246.9410224563226, 1958.1284360312443, 1901.0992330045053, 2020.9146854885541, 2011.646462, 38.24)]
        [InlineData("Kerbin 100-120", 700000, 2246.1395453405958, 2261.9021214993945, 1958.1284360312443, 1901.0992330045053, 2063.453075921432, 1947.580420, 8.11)]
        [InlineData("Kerbin 100-120", 700000, 2246.1395453405958, 2261.9021214993945, 1958.1284360312443, 1901.0992330045053, 2063.453075921432, 2063.141918, 44.71)]
        [InlineData("Kerbin 100-150x3000", 700000, 2246.1395453405958, 2906.4894741118405, 1958.1284360312443, 1901.0992330045053, 11940.572076179757, 2610.718996, 0.0)]
        [InlineData("Kerbin 100x300-250", 700000, 2382.3907560024059, 2352.3142835257499, 2392.3741149153993, 2209.167041583217, 2476.5046834651316, 2255.360077, 14.74)]
        [InlineData("Jool 250-260", 6250000, 6723.4276972389607, 6726.1143817406937, 5840.757116492674, 5805.747641734559, 6028.8359009447195, 6022.226962, 129.70)]
        [InlineData("Jool 250-260", 6250000, 6723.4276972389607, 6726.1143817406937, 5840.757116492674, 5805.747641734559, 6028.8359009447195, 5806.185510, 26.69)]
        public void OneInstantBurn_GivesTheReferenceLapsAndFuel(
            string name, double radius, double stationSpeed, double transferSpeed, double stationLap,
            double shortest, double longest, double lap, double fuel)
        {
            bool jool = name.StartsWith("Jool", StringComparison.Ordinal);
            BodyRotation body = jool ? Jool : StationMeetingPointTests.Kerbin;
            foreach (double tilt in new[] { 0.0, 30.0 })
            {
                CirclingDeparture table = FromInstants(
                    Burn(body, radius, stationSpeed, transferSpeed, 5000.0, tilt), body,
                    jool ? JoolLimits : StationLadderDirectCoastTests.Kerbin(), stationLap, 5000.0, out _);
                Assert.True(Math.Abs(table.ShortestLapSeconds - shortest) < 1e-3, table.ToString());
                Assert.True(Math.Abs(table.LongestLapSeconds - longest) < 1e-3, table.ToString());
                CirclingPick p = table.For(lap);
                Assert.Equal(CirclingRefusal.None, p.Refusal);
                Assert.True(Math.Abs(p.DeltaV - fuel) < 0.01, p.DeltaV.ToString("R"));
                Assert.InRange(p.AtUT, 5000.0, 5000.01);
                AssertOrbit(table, p, body.GravParameter, new Vector3d(radius, 0.0, 0.0));
                Assert.False(table.For(shortest - 1.0).Found);
                Assert.False(table.For(longest + 1.0).Found);
            }
        }

        // ---- Refusals ----------------------------------------------------------------------

        [Fact]
        public void EachRefusal_NamesItsReason()
        {
            CirclingDeparture table = KerbinBurn(100000.0, 2246.14, 2352.31);
            Assert.Equal(CirclingRefusal.PeriapsisTooLow, table.For(1800.0).Refusal);
            Assert.Equal(CirclingRefusal.TooMuchFuel, table.For(2500.0).Refusal);
            Assert.Equal(CirclingRefusal.CrossesMoon, table.For(50000.0).Refusal);
            Assert.Equal(CirclingRefusal.UnusableInput, table.For(double.NaN).Refusal);
            Assert.Equal(CirclingRefusal.UnusableInput, table.For(0.0).Refusal);

            BodyOrbitLimits small = StationLadderDirectCoastTests.Kerbin();
            small.Moons = null;
            small.SoiRadius = 900000.0;
            Assert.Equal(CirclingRefusal.ApoapsisLeavesSphere, KerbinBurn(100000.0, 2246.14, 2352.31, small).For(2600.0).Refusal);
        }

        [Fact]
        public void Build_WithoutAUsableLeg_NamesWhy()
        {
            CirclingRefusal Why(CirclingDepartureQuery q)
            {
                Assert.Null(CirclingDeparture.Build(q, out CirclingRefusal why));
                return why;
            }
            var query = new CirclingDepartureQuery
            {
                UndockUT = 1000.0, ApproachStartUT = 2000.0, Body = StationMeetingPointTests.Kerbin,
                Limits = StationLadderDirectCoastTests.Kerbin(), OriginPeriodSeconds = 1958.0, SpanSeconds = 3000.0,
            };
            Assert.Equal(CirclingRefusal.NoInstants, Why(query));
            CirclingDepartureQuery bad = query;
            bad.Body = null;
            Assert.Equal(CirclingRefusal.UnusableInput, Why(bad));
            bad = query;
            bad.ApproachStartUT = 1000.0;
            Assert.Equal(CirclingRefusal.UnusableInput, Why(bad));
            bad = query;
            bad.OriginPeriodSeconds = double.NaN;
            Assert.Equal(CirclingRefusal.UnusableInput, Why(bad));
            // A coast that dips into the air gives instants but no orbit.
            var coast = new[]
            {
                new OrbitSegment { bodyName = "Kerbin", startUT = 1100.0, endUT = 1900.0, semiMajorAxis = 650000.0, eccentricity = 0.05, epoch = 1100.0 },
            };
            query.Segments = coast;
            Assert.Equal(CirclingRefusal.PeriapsisTooLow, Why(query));
            // A predicted tail was never flown.
            coast[0].isPredicted = true;
            Assert.Equal(CirclingRefusal.NoInstants, Why(query));
        }

        [Fact]
        public void At_GivesAStoredOrbitBack_AndRefusesAPlaceTheLegNoLongerHas()
        {
            CirclingDeparture table = KerbinBurn(100000.0, 2246.14, 2352.31, tiltDeg: 30.0);
            CirclingPick p = table.For(2180.0);
            CirclingPick again = table.At(p.AtUT, p.LapSeconds);
            Assert.True(again.Found);
            Assert.True((again.Position - p.Position).magnitude < 1e-6);
            Assert.True((again.Velocity - p.Velocity).magnitude < 1e-6);
            Assert.Equal(CirclingRefusal.NoInstants, table.At(p.AtUT + 1.0, p.LapSeconds).Refusal);
            Assert.Equal(CirclingRefusal.PeriapsisTooLow, table.At(p.AtUT, 1500.0).Refusal);
        }

        // ---- The recorded flights ----------------------------------------------------------

        internal static CirclingDeparture Recorded(
            string fixture, string treeId, string shipId, double undockUT, double approachUT, double stationLap,
            out Recording ship)
        {
            RouteDestinationLockTests.Loaded f = RouteDestinationLockTests.Load(fixture, treeId);
            ship = f.Committed.Single(r => r.RecordingId == shipId);
            CirclingDeparture table = CirclingDeparture.Build(new CirclingDepartureQuery
            {
                Sections = ship.TrackSections, Segments = ship.OrbitSegments, UndockUT = undockUT, ApproachStartUT = approachUT,
                Body = StationMeetingPointTests.Kerbin, Limits = StationLadderDirectCoastTests.Kerbin(),
                OriginPeriodSeconds = stationLap, SpanSeconds = 5000.0,
            }, out CirclingRefusal why);
            Assert.True(table != null, why.ToString());
            return table;
        }

        // Where the ship is drawn at `ut`: on the line between the two recorded points around it, in
        // the turning body's frame, or on its recorded coast.
        internal static Vector3d DrawnAt(Recording ship, double ut)
        {
            foreach (TrackSection s in ship.TrackSections)
            {
                List<TrajectoryPoint> points = s.referenceFrame == ReferenceFrame.Relative ? s.bodyFixedFrames : s.frames;
                for (int i = 1; i < (points?.Count ?? 0); i++)
                {
                    if (!(points[i - 1].ut <= ut && ut <= points[i].ut))
                        continue;
                    Vector3d At(TrajectoryPoint p) => StationMeetingPointMath.BodyFixedToStoredInertial(
                        p.latitude, p.longitude, p.altitude, StationMeetingPointTests.Kerbin, ut);
                    double share = (ut - points[i - 1].ut) / (points[i].ut - points[i - 1].ut);
                    return At(points[i - 1]) + (At(points[i]) - At(points[i - 1])) * share;
                }
            }
            OrbitSegment coast = ship.OrbitSegments.First(o => !o.isPredicted && o.startUT <= ut && ut <= o.endUT);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(coast, KerbinMu, out TwoBodyOrbit orbit));
            return orbit.GetPositionAtUT(ut);
        }

        [Theory]
        [InlineData("station-direct-recorded", "7cf9ba6a4a054634b29fddbb67cf2490", 1044.95, 2178.13, 1958.0,
            1864.14, 2020.79, 1125.434, 2100.113, 25.23)]
        [InlineData("station-phasing-recorded", "bb1348c6f8c54dc48471d47b4fe550af", 2952.55, 7916.21, 1957.13,
            1862.11, 2019.42, 3039.37, 7864.97, 23.64)]
        public void RecordedDeparture_EachLapHasItsPlaceOnTheRecording(
            string fixture, string shipId, double undockUT, double approachUT, double stationLap,
            double shortest, double longest, double placeFor1957, double placeFor1905, double fuelFor1865)
        {
            CirclingDeparture table = Recorded(fixture, TreeOf(fixture), shipId, undockUT, approachUT, stationLap, out Recording ship);
            Assert.True(Math.Abs(table.ShortestLapSeconds - shortest) < 0.1 && Math.Abs(table.LongestLapSeconds - longest) < 0.1, table.ToString());
            Assert.True(Math.Abs(table.For(1957.0).AtUT - placeFor1957) < 1.0, table.For(1957.0).AtUT.ToString("R"));
            Assert.True(Math.Abs(table.For(1905.0).AtUT - placeFor1905) < 1.0, table.For(1905.0).AtUT.ToString("R"));
            Assert.True(Math.Abs(table.For(1865.0).DeltaV - fuelFor1865) < 0.1, table.For(1865.0).DeltaV.ToString("R"));
            int free = 0, bought = 0;
            for (double lap = Math.Ceiling(table.ShortestLapSeconds); lap < table.LongestLapSeconds; lap += 4.0)
            {
                CirclingPick p = table.For(lap);
                Assert.True(p.Found, lap + " " + p.Refusal);
                Assert.InRange(p.DeltaV, 0.0, table.MaxDeltaV + 1e-6);
                Assert.InRange(p.AtUT, undockUT, approachUT);
                AssertOrbit(table, p, KerbinMu, DrawnAt(ship, p.AtUT));
                CirclingPick again = table.At(p.AtUT, p.LapSeconds);
                Assert.True(again.Found && (again.Position - p.Position).magnitude < 1e-3 && Math.Abs(again.SpeedStep - p.SpeedStep) < 1e-3);
                if (p.DeltaV < 0.01) free++; else bought++;
            }
            Assert.True(free > 3 && bought > 3);
        }

        internal static string TreeOf(string fixture)
            => FixtureCorpus.ScenarioNode(System.IO.Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture))
                .GetNodes("RECORDING_TREE")[0].GetValue("id");
    }
}
