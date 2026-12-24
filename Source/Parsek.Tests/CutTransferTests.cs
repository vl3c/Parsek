using System;
using System.Collections.Generic;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A transfer between planets whose recording was cut in rows is read across the cut (todo LOOP-CUT-TRANSFER-NEVER-AIMED;
    /// <see cref="MissionLoopUnitBuilder.TryReadCutTransfer"/>). The whole path, from the reading to the drawn ship, is
    /// `moho-ground-kerbin-orbit`, `eeloo-ground-kerbin-orbit` and `plock-ground-kerbin-orbit` of the rule matrices, and with stops round the Sun
    /// `kerbin-jool-burn-round-the-sun` and `kerbin-sarnus-burn-round-the-sun`.
    /// </summary>
    [Collection("Sequential")]
    public class CutTransferTests
    {
        private sealed class Bodies : IBodyInfo
        {
            public double RotationPeriod(string b) => b == "Kerbin" ? 21549.425 : double.NaN;
            public double OrbitPeriod(string b) =>
                b == "Kerbin" ? 9203545.0 : b == "Duna" ? 17315400.0 : b == "Mun" ? 138984.4 : b == "Minmus" ? 1077310.5 : double.NaN;
            public string ReferenceBodyName(string b) =>
                b == "Kerbin" || b == "Duna" ? "Sun" : b == "Mun" || b == "Minmus" ? "Kerbin" : null;
            public double SoiRadius(string b) => double.NaN;
            public double OrbitalVelocity(string b) => double.NaN;
            public double GravParameter(string b) =>
                b == "Sun" ? 1.1723328e18 : b == "Kerbin" ? 3.5316e12 : b == "Duna" ? 3.0136321e11 : 6.5138398e10;
            public double Radius(string b) => 6.0e5;
            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
            { periodSeconds = double.NaN; orbitBodyName = null; return false; }
        }

        private static OrbitSegment Seg(string body, double start, double end) => new OrbitSegment
        {
            bodyName = body, startUT = start, endUT = end, semiMajorAxis = body == "Sun" ? 2.4e10 : 1.0e7,
        };

        private static Recording Row(string id, string chain, string guid, params OrbitSegment[] segs)
        {
            var rec = new Recording
            {
                RecordingId = id, ChainId = chain, RecordedVesselGuid = guid,
                ExplicitStartUT = segs[0].startUT, ExplicitEndUT = segs[segs.Length - 1].endUT,
            };
            rec.OrbitSegments.AddRange(segs);
            return rec;
        }

        private static bool Read(out ReaimMissionPlan plan, out List<OrbitSegment> segments, out int row, params Recording[] rows)
        {
            var members = new List<int>();
            for (int i = 0; i < rows.Length; i++)
                members.Add(i);
            return MissionLoopUnitBuilder.TryReadCutTransfer(rows, members, new Bodies(), false, out plan, out segments, out row);
        }

        [Fact]
        public void ACutAtTheEdgeOfTheFirstPlanet_IsReadAcross()
        {
            Assert.True(Read(out ReaimMissionPlan plan, out List<OrbitSegment> segments, out int row,
                Row("way-out", "c", "g", Seg("Kerbin", 100, 200)),
                Row("transfer", "c", "g", Seg("Sun", 200, 300), Seg("Duna", 300, 400))));
            Assert.Equal("Kerbin", plan.LaunchBody);
            Assert.Equal("Duna", plan.TargetBody);
            Assert.Equal(200, plan.RecordedDepartureUT);
            Assert.Equal(300, plan.RecordedArrivalUT);
            Assert.Equal(1, row);
            Assert.Equal(3, segments.Count);
            Assert.Null(plan.FlightRows);
        }

        [Fact]
        public void ACutAtTheEdgeOfTheTarget_IsReadAcross_WhateverTheOrderOfTheRows()
        {
            Assert.True(Read(out ReaimMissionPlan plan, out List<OrbitSegment> segments, out int row,
                Row("arrival", "c", "g", Seg("Duna", 300, 400)),
                Row("transfer", "c", "g", Seg("Kerbin", 100, 200), Seg("Sun", 200, 300))));
            Assert.Equal("Duna", plan.TargetBody);
            Assert.Equal(1, row);
            Assert.Equal(100, segments[0].startUT);
        }

        // Out of Kerbin, two stops round the Sun, and Duna: the burns at 220 and 280 cut the leg in three rows, the capture at 350
        // leaves the last orbit in a fifth.
        private static Recording[] LegInThreeRows() => new[]
        {
            Row("climb", "c", "g", Seg("Kerbin", 100, 150)),
            Row("way-out", "c", "g", Seg("Kerbin", 150, 200), Seg("Sun", 200, 220)),
            Row("stay", "c", "g", Seg("Sun", 220, 280)),
            Row("arrival", "c", "g", Seg("Sun", 280, 300), Seg("Duna", 300, 350)),
            Row("orbit", "c", "g", Seg("Duna", 350, 400)),
        };

        [Fact]
        public void ALegRoundTheSunInThreeRows_IsReadWhole_AndTheLastRowIsTheTransfer()
        {
            Assert.True(Read(out ReaimMissionPlan plan, out List<OrbitSegment> segments, out int row, LegInThreeRows()));
            Assert.Equal(3, row);
            Assert.Equal(200, plan.RecordedDepartureUT);
            Assert.Equal(300, plan.RecordedArrivalUT);
            foreach (string id in new[] { "way-out", "stay", "arrival" })
                Assert.True(plan.FlightRows.Holds(id), id);
            foreach (string id in new[] { "climb", "orbit", null })
                Assert.False(plan.FlightRows.Holds(id), id);
            Assert.Equal(segments, plan.FlightRows.Segments);
        }

        // catches: a row before the last burn that is drawn as recorded beside the aimed ones, and two rows that build two answers.
        [Fact]
        public void EveryRowOfTheLeg_ReadsTheSameWindow_AndDrawsItsOwnPart()
        {
            Recording[] rows = LegInThreeRows();
            Read(out ReaimMissionPlan plan, out _, out _, rows);
            var schedule = new ReaimWindowPlanner.ReaimWindowSchedule { Valid = true, FirstDepartureUT = 1000 };
            ReaimMemberKey Key(int i) => ReaimMemberKey.Compute(rows[i].RecordingId, rows[i].OrbitSegments, plan, schedule);
            Assert.True(Key(1).Eligible && Key(2).Eligible && Key(3).Eligible);
            Assert.False(Key(0).Eligible || Key(4).Eligible);
            Assert.Equal(Key(3).Digest, Key(1).Digest);
            Assert.Equal(Key(3).Digest, Key(2).Digest);

            // A window that keeps the orbit before the last burn up to its end and arrives 20 s later than flown.
            var window = new List<OrbitSegment>
            {
                Seg("Kerbin", 150, 200), Seg("Sun", 200, 220), Seg("Sun", 220, 290), Seg("Sun", 290, 320), Seg("Duna", 320, 370),
            };
            List<OrbitSegment> Part(string id) => ReaimFlightRows.PartOf(plan.FlightRows, id, window);
            Assert.Equal(new[] { (150.0, 200.0), (200.0, 220.0) }, Part("way-out").ConvertAll(s => (s.startUT, s.endUT)));
            Assert.Equal(new[] { (220.0, 280.0) }, Part("stay").ConvertAll(s => (s.startUT, s.endUT)));
            Assert.Equal(new[] { (280.0, 290.0), (290.0, 320.0), (320.0, 370.0) }, Part("arrival").ConvertAll(s => (s.startUT, s.endUT)));
            Assert.Same(window, Part("climb"));
            Assert.Null(ReaimFlightRows.PartOf(plan.FlightRows, "stay", null));
        }

        // catches: another cut of the same flight that reads the first one's cached window.
        [Fact]
        public void AFlightCutAtAnotherInstant_HasItsOwnWindows()
        {
            Recording[] a = LegInThreeRows(), b = LegInThreeRows();
            b[1].ExplicitEndUT = b[2].ExplicitStartUT = 215;
            ulong Digest(Recording[] rows)
            {
                Read(out ReaimMissionPlan plan, out _, out _, rows);
                return ReaimMemberKey.Compute("stay", rows[2].OrbitSegments, plan,
                    new ReaimWindowPlanner.ReaimWindowSchedule { Valid = true, FirstDepartureUT = 1000 }).Digest;
            }
            Assert.Equal(Digest(a), Digest(LegInThreeRows()));
            Assert.NotEqual(Digest(a), Digest(b));
        }

        // catches: a slingshot cut in rows, aimed at the planet it only swings past.
        [Theory]
        [InlineData(1.4, false)]
        [InlineData(0.2, true)]
        public void APlanetTheShipOnlyPasses_IsNoTarget(double eccentricityThere, bool read)
        {
            OrbitSegment There(double start, double end)
            {
                OrbitSegment s = Seg("Duna", start, end);
                s.eccentricity = eccentricityThere;
                return s;
            }
            Assert.Equal(read, Read(out _, out _, out _,
                Row("way-out", "c", "g", Seg("Kerbin", 100, 200), Seg("Sun", 200, 250)),
                Row("in", "c", "g", Seg("Sun", 250, 300), There(300, 320)),
                Row("on", "c", "g", There(320, 340), Seg("Sun", 340, 500))));
        }

        [Fact]
        public void RowsOfTwoShips_AreNeverJoined()
        {
            OrbitSegment[] way = { Seg("Kerbin", 100, 200) }, transfer = { Seg("Sun", 200, 300), Seg("Duna", 300, 400) };
            Assert.False(Read(out _, out _, out _, Row("a", "c", "g", way), Row("b", "other", "g", transfer)));
            Assert.False(Read(out _, out _, out _,
                Row("a", "c", "11111111111111111111111111111111", way), Row("b", "c", "22222222222222222222222222222222", transfer)));
            Assert.False(Read(out _, out _, out _, Row("a", null, "g", way), Row("b", null, "g", transfer)));
        }

        [Fact]
        public void BetweenTwoMoons_ThePeriodsKeepTheFlight()
        {
            // Aimed as a transfer, a flight from Slate to Tekto met Tekto's edge with a corner of 113 degrees; timed by the
            // moons' periods it flies as recorded.
            Assert.False(Read(out _, out _, out _,
                Row("a", "c", "g", Seg("Mun", 100, 200)),
                Row("b", "c", "g", Seg("Kerbin", 200, 300), Seg("Minmus", 300, 400))));
        }
    }
}
