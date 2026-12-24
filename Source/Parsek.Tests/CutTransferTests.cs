using System;
using System.Collections.Generic;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A transfer between planets whose recording was cut in rows is read across the cut (todo LOOP-CUT-TRANSFER-NEVER-AIMED;
    /// <see cref="MissionLoopUnitBuilder.TryReadCutTransfer"/>). The whole path, from the reading to the drawn ship, is
    /// `moho-ground-kerbin-orbit`, `eeloo-ground-kerbin-orbit` and `plock-ground-kerbin-orbit` of the rule matrices.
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

        [Fact]
        public void ALegRoundTheSunInTwoRows_IsNotRead()
        {
            Assert.False(Read(out ReaimMissionPlan plan, out List<OrbitSegment> segments, out int row,
                Row("way-out", "c", "g", Seg("Kerbin", 100, 200), Seg("Sun", 200, 250)),
                Row("arrival", "c", "g", Seg("Sun", 250, 300), Seg("Duna", 300, 400))));
            Assert.False(plan.Supported);
            Assert.Null(segments);
            Assert.Equal(-1, row);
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
