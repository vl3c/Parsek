using System;
using System.Collections.Generic;
using Xunit;
using D = Parsek.Tests.StationLadderDirectCoastTests;

namespace Parsek.Tests
{
    /// <summary>
    /// The coast a supply route's run changes on its way back to the start station
    /// (docs/dev/plans/plan-one-wait-schedule.md, commit 3), read from the recording alone:
    /// Station A 1957 s, Station B 1895 s, the ship leaves B at 20000 and docks at A at 40000.
    /// </summary>
    [Collection("Sequential")]
    public class RouteWayBackCoastTests : IDisposable
    {
        private const double Mu = StationMeetingPointTests.KerbinMu;
        private const double UndockB = 20000.0, DockA = 40000.0, CoastSma = D.TransferSma;

        public RouteWayBackCoastTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static double SmaOf(double lap) => Math.Pow(Mu * lap * lap / (4.0 * Math.PI * Math.PI), 1.0 / 3.0);

        // A meeting on a circular orbit with this lap.
        private static StationMeetingPoint Meeting(double lap, double ut, bool velocity = true)
        {
            double r = SmaOf(lap);
            return new StationMeetingPoint
            {
                BodyName = "Kerbin", UT = ut, Inertial = new Vector3d(r, 0.0, 0.0),
                HasVelocity = velocity, InertialVelocity = new Vector3d(0.0, Math.Sqrt(Mu / r), 0.0),
            };
        }

        private sealed class Bodies : IBodyInfo, IBodyOrbitLimitsSource
        {
            public double RotationPeriod(string b) => 21549.425;
            public double OrbitPeriod(string b) => double.NaN;
            public double SoiRadius(string b) => 84159286.0;
            public double OrbitalVelocity(string b) => double.NaN;
            public string ReferenceBodyName(string b) => null;
            public double Radius(string b) => 600000.0;
            public double GravParameter(string b) => Mu;
            public bool TryGetVesselOrbit(uint pid, string guid, out double period, out string body)
            {
                period = double.NaN;
                body = null;
                return false;
            }
            public bool TryGetOrbitLimits(string b, out BodyOrbitLimits limits)
            {
                limits = D.Kerbin();
                return b == "Kerbin";
            }
        }

        private static StationLadderCoast Read(out string why, double lapA, bool velocity, params OrbitSegment[] segments)
        {
            var ship = new Recording { RecordingId = "back", VesselPersistentId = 5u };
            ship.OrbitSegments.AddRange(segments);
            var tree = new RecordingTree { Id = "t" };
            tree.Recordings["back"] = ship;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "u", Type = BranchPointType.Undock, UT = UndockB, ChildRecordingIds = new List<string> { "back" },
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "d", Type = BranchPointType.Dock, UT = DockA, ParentRecordingIds = new List<string> { "back" },
            });
            var back = new StationLockResult
            {
                HaveMeeting = true, Meeting = Meeting(lapA, DockA - 300.0, velocity),
                Candidate = new StationMeetingCandidate { UT = DockA, Carrier = ship },
            };
            return MissionLoopUnitBuilder.ReadCoastBack(
                new List<Recording> { ship }, new List<int> { 0 }, tree, back, Meeting(D.TB, 10000.0),
                0.0, DockA, new Bodies(), out why);
        }

        [Fact]
        public void RecordedLap_IsTheMeetingsOrbit()
        {
            Assert.Equal(D.TA, MissionLoopUnitBuilder.RecordedLapSeconds(Meeting(D.TA, 0.0), Mu), 6);
            Assert.True(double.IsNaN(MissionLoopUnitBuilder.RecordedLapSeconds(Meeting(D.TA, 0.0, false), Mu)));
        }

        // catches: a coast before the ship left the destination, or one after it met the start
        // station, taken for the way back; the first of two coasts taken for the last.
        [Fact]
        public void LastWholeLapCoastBetweenTheUndockAndTheReturn()
        {
            double lap = D.LapOf(CoastSma);
            StationLadderCoast c = Read(out string why, D.TA, true,
                D.Seg(12000.0, 19900.0), D.Seg(20500.0, 20500.0 + 2.2 * lap, CoastSma * 1.2),
                D.Seg(30000.0, 30000.0 + 3.4 * lap));
            Assert.Null(why);
            Assert.Equal(30000.0, c.StartUT);
            Assert.Equal(3L, c.RecordedLaps);
            Assert.Equal(lap, c.PeriodSeconds, 6);
            Assert.False(c.HoldsClock);
            Assert.Equal(DockA, c.SpanSeconds);
            Assert.Null(Read(out why, D.TA, true, D.Seg(12000.0, 19900.0)));
        }

        // catches: whole laps on the start station's own orbit taken although they move nothing,
        // when a transfer under one lap would; and a coast found without the station's lap.
        [Fact]
        public void WholeLapsBesideTheStartStation_GiveWayToTheTransfer()
        {
            StationLadderCoast c = Read(out string why, D.TA, true,
                D.Seg(21000.0, 21900.0), D.Seg(25000.0, 25000.0 + 2.5 * D.TA, SmaOf(D.TA), 0.0));
            Assert.Null(why);
            Assert.True(c.HoldsClock);
            Assert.Equal(21000.0, c.StartUT);
            Assert.Null(Read(out why, D.TA, false, D.Seg(21000.0, 21900.0)));
            Assert.NotNull(why);
        }
    }
}
