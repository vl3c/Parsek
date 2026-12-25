using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Which laps of a waiting ship may change beside the other ships a mission draws
    /// (<see cref="LapsBesideOtherShips"/>). The ship goes round the Mun for forty laps from UT 0.</summary>
    public class LapsBesideOtherShipsTests
    {
        private const double Mu = 6.5138398e10, Sma = 230000.0;
        private static readonly double Lap = ReaimLoiterCompressor.OrbitalPeriod(Sma, Mu);

        private readonly List<Recording> rows = new List<Recording>();
        private readonly List<BranchPoint> branches = new List<BranchPoint>();

        public LapsBesideOtherShipsTests()
        {
            Row("ship", 0.0, 40.0).OrbitSegments.Add(Orbit(0.0, 40.0));
        }

        private static OrbitSegment Orbit(double fromLap, double toLap, double sma = Sma, double startAnomaly = 0.0) => new OrbitSegment
        {
            bodyName = "Mun", startUT = fromLap * Lap, endUT = toLap * Lap, semiMajorAxis = sma, epoch = 0.0, meanAnomalyAtEpoch = startAnomaly
        };

        private Recording Row(string id, double fromLap, double toLap)
        {
            var r = new Recording { RecordingId = id, VesselName = id, ExplicitStartUT = fromLap * Lap, ExplicitEndUT = toLap * Lap };
            rows.Add(r);
            return r;
        }

        private static void Section(Recording r, SegmentEnvironment environment, double fromLap, double toLap)
            => r.TrackSections.Add(new TrackSection { environment = environment, startUT = fromLap * Lap, endUT = toLap * Lap });

        private void Branch(BranchPointType type, double lap, string[] parents, params string[] children)
            => branches.Add(new BranchPoint
            {
                Id = "bp" + branches.Count, Type = type, UT = lap * Lap, ParentRecordingIds = parents.ToList(), ChildRecordingIds = children.ToList()
            });

        // The parts laps may change in, as "from..to" in laps.
        private string Free(params int[] own)
        {
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            for (int i = 0; i < rows.Count; i++)
                windows[i] = new GhostPlaybackLogic.LoopUnit.MemberWindow(rows[i].StartUT, rows[i].EndUT);
            List<OrbitSegment> orbits = rows[0].OrbitSegments;
            List<ReaimLoiterCompressor.LoiterRun> parts = LapsBesideOtherShips
                .Read(rows, windows, new HashSet<int>(own.Concat(new[] { 0 })), branches, _ => Mu)
                .FreeParts(ReaimLoiterCompressor.DetectRuns(orbits, _ => Mu), orbits);
            Assert.All(parts, p => Assert.Equal((long)Math.Floor((p.EndUT - p.StartUT) / Lap + 1e-6), p.WholeRevs));
            return string.Join(" ", parts.Select(p => FormattableString.Invariant($"{p.StartUT / Lap:0.##}..{p.EndUT / Lap:0.##}")));
        }

        [Fact]
        public void Alone_EveryLapMayChange() => Assert.Equal("0..40", Free());

        [Fact]
        public void ADroppedStageAndTheShipsOwnRows_ChangeNothing()
        {
            Row("stage", 5.0, 20.0).IsDebris = true;
            Row("own", 5.0, 20.0);
            Assert.Equal("0..40", Free(2));
        }

        [Fact]
        public void WhileALanderIsDown_NoLapMayChange()
        {
            Recording lander = Row("lander", 10.0, 30.0);
            lander.OrbitSegments.Add(Orbit(10.0, 14.0));
            Section(lander, SegmentEnvironment.ExoPropulsive, 14.0, 15.0);
            Section(lander, SegmentEnvironment.SurfaceStationary, 15.0, 27.0);
            Section(lander, SegmentEnvironment.ExoPropulsive, 27.0, 28.0);
            lander.OrbitSegments.Add(Orbit(28.0, 30.0));
            Branch(BranchPointType.Undock, 10.0, new[] { "ship" }, "lander");
            Branch(BranchPointType.Dock, 30.0, new[] { "ship", "lander" });
            Assert.Equal("0..10 10..14 28..30 30..40", Free());
        }

        // Standing for good is no reason to wait; standing until it lifts off is: the ground would not be back under its orbit.
        [Fact]
        public void ALanderThatNeverLiftsOffAgain_LetsLapsChange()
        {
            Recording lander = Row("lander", 10.0, 40.0);
            Section(lander, SegmentEnvironment.ExoPropulsive, 10.0, 11.0);
            Section(lander, SegmentEnvironment.SurfaceStationary, 11.0, 20.0);
            Section(lander, SegmentEnvironment.SurfaceStationary, 20.0, 40.0);
            Assert.Equal("0..10 11..40", Free());
        }

        // catches: a lander out of sight, of which only the place it stands at is kept, taken for one that may lift off.
        [Fact]
        public void ALanderKeptAsAPlaceAlone_LetsLapsChange()
        {
            Recording lander = Row("lander", 10.0, 40.0);
            Section(lander, SegmentEnvironment.ExoPropulsive, 10.0, 11.0);
            Section(lander, SegmentEnvironment.SurfaceStationary, 11.0, 11.5);
            lander.SurfacePos = new SurfacePosition { body = "Mun" };
            Assert.Equal("0..10 11..40", Free());

            Section(Row("later", 40.0, 41.0), SegmentEnvironment.ExoPropulsive, 40.0, 41.0);
            Branch(BranchPointType.EVA, 40.0, new[] { "lander" }, "later");
            Assert.Equal("0..10", Free());
        }

        [Fact]
        public void ALanderWhoseLaterRecordingLiftsOff_LetsNoneChange()
        {
            Section(Row("lander", 10.0, 20.0), SegmentEnvironment.SurfaceStationary, 10.0, 20.0);
            Section(Row("later", 20.0, 30.0), SegmentEnvironment.ExoPropulsive, 20.0, 30.0);
            Branch(BranchPointType.EVA, 20.0, new[] { "lander" }, "later");
            Assert.Equal("0..10 30..40", Free());
        }

        // A ship that is met again has to be back in its place after the laps.
        [Theory]
        [InlineData(1.0, true, "0..40")]
        [InlineData(1.000002, true, "0..24")]
        [InlineData(1.00001, true, "")] // four laps would do, but a launch may add up to ten
        [InlineData(1.01, true, "")]
        [InlineData(0.62996052494743658, true, "0..40")]
        [InlineData(1.58740105196819947, true, "")]
        [InlineData(1.01, false, "0..40")]
        public void AShipInAnotherOrbit_CountsOnlyWhenItIsMetAgain(double size, bool met, string expected)
        {
            Row("other", 0.0, 40.0).OrbitSegments.Add(Orbit(0.0, 40.0, Sma * size));
            if (met) Branch(BranchPointType.Dock, 40.0, new[] { "ship", "other" });
            Assert.Equal(expected, Free());
        }

        [Fact]
        public void OneOrbitRecordedInPieces_IsOneOrbit_AndAnotherAfterABurnIsNot()
        {
            Recording other = Row("other", 0.0, 40.0);
            other.OrbitSegments.Add(Orbit(0.0, 10.0));
            other.OrbitSegments.Add(Orbit(10.01, 20.0));
            other.OrbitSegments.Add(Orbit(20.1, 40.0, startAnomaly: 0.5));
            Branch(BranchPointType.Dock, 40.0, new[] { "ship", "other" });
            Assert.Equal("0..20 20.1..40", Free());
        }

        // A kerbal floats beside the ship: its walk is not skipped.
        [Fact]
        public void AWalkInSpace_IsShownWhole()
        {
            Section(Row("kerbal", 5.0, 7.5), SegmentEnvironment.ExoBallistic, 5.0, 7.5);
            Branch(BranchPointType.EVA, 5.0, new[] { "ship" }, "kerbal");
            Branch(BranchPointType.Board, 7.5, new[] { "ship", "kerbal" });
            Assert.Equal("0..5 7.5..40", Free());
        }

        private LapsBesideOtherShips Read(params int[] own)
        {
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            for (int i = 0; i < rows.Count; i++)
                windows[i] = new GhostPlaybackLogic.LoopUnit.MemberWindow(rows[i].StartUT, rows[i].EndUT);
            return LapsBesideOtherShips.Read(rows, windows, new HashSet<int>(own.Concat(new[] { 0 })), branches, _ => Mu);
        }

        private void ATugLeavesInTheOrbitAndComesBack()
        {
            Recording tug = Row("tug", 10.0, 30.0);
            tug.OrbitSegments.Add(Orbit(10.0, 14.0));
            tug.OrbitSegments.Add(Orbit(15.0, 27.0, Sma * 1.3));
            tug.OrbitSegments.Add(Orbit(28.0, 30.0));
            Branch(BranchPointType.Undock, 10.0, new[] { "ship" }, "tug");
            Branch(BranchPointType.Dock, 30.0, new[] { "ship", "tug" });
        }

        // The clock waits only where the tug is not away; for a wait that is no whole number of laps only where it is not there.
        [Theory]
        [InlineData(1.0, 5.0, "5")]
        [InlineData(1.0, 12.0, "12")]
        [InlineData(1.0, 16.0, "14")]
        [InlineData(1.0, 25.0, "28")]
        [InlineData(double.NaN, 12.0, "10")]
        [InlineData(double.NaN, 25.0, "30")]
        public void TheClockWaits_WhereEveryOtherShipGoesOn(double laps, double at, string expected)
        {
            ATugLeavesInTheOrbitAndComesBack();
            Assert.Equal(expected, (Read().WaitNear(at * Lap, 0.0, 40.0 * Lap, laps * Lap, 30) / Lap).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(double.NaN, Read().WaitNear(16.0 * Lap, 15.0 * Lap, 27.0 * Lap, laps * Lap, 30));
        }

        // catches: the clock held at the very end of a piece of the coast, where the ship is on physics again and would
        // stand still for all its extra laps.
        [Theory]
        [InlineData(false, 0.44)]
        [InlineData(true, 0.20)]
        public void ACoastATugLeavesFrom_IsHeldWhereTheShipGoesRound(bool tug, double expected)
        {
            rows.Clear();
            Recording first = Row("first", 0.0, 0.21), then = Row("then", 0.21, 0.95);
            first.OrbitSegments.Add(Orbit(0.0, 0.20));
            then.OrbitSegments.Add(Orbit(0.22, 0.88));
            Section(first, SegmentEnvironment.ExoBallistic, 0.20, 0.21);
            Section(then, SegmentEnvironment.ExoBallistic, 0.21, 0.22);
            if (tug)
            {
                Row("tug", 0.21, 0.90).OrbitSegments.Add(Orbit(0.23, 0.88, 1.3 * Sma));
                Branch(BranchPointType.JointBreak, 0.21, new[] { "first" }, "then", "tug");
                Branch(BranchPointType.Dock, 0.90, new[] { "then", "tug" });
            }
            StationLadderCoast coast = StationLadderCoast.FromDirect(new DirectCoastQuery
            {
                Segments = new[] { first.OrbitSegments[0], then.OrbitSegments[0] }, UndockUT = -10.0, MeetingUT = 0.94 * Lap, StationBody = "Mun",
                Limits = new BodyOrbitLimits { BodyName = "Mun", Radius = 200000.0, GravParameter = Mu, SoiRadius = 2429559.0 },
                OriginPeriodSeconds = 0.9 * Lap, OriginToleranceSeconds = 10.0, DestinationPeriodSeconds = 1.31 * Lap,
                DestinationToleranceSeconds = 10.0, SpanSeconds = 2.0 * Lap, Beside = tug ? Read(1) : null
            }, out DirectCoastRefusal refusal, out string detail);
            Assert.True(coast != null, refusal + " " + detail);
            Assert.InRange(coast.HoldUT, expected * Lap - 2.0, expected * Lap + 1e-6);
            Assert.Contains(rows.Take(2), r => GhostPlaybackLogic.MemberFliesOrbitAt(r, coast.HoldUT));
        }

        // Four laps of another lap are in place, thirty are not.
        [Fact]
        public void TheMostLapsAPlaceAdds_DecideWhetherAShipIsBack()
        {
            Row("other", 0.0, 40.0).OrbitSegments.Add(Orbit(0.0, 40.0, Sma * 1.00001));
            Branch(BranchPointType.Dock, 40.0, new[] { "ship", "other" });
            Assert.Equal(20.0 * Lap, Read().WaitNear(20.0 * Lap, 0.0, 40.0 * Lap, Lap, 4));
            Assert.Equal(double.NaN, Read().WaitNear(20.0 * Lap, 0.0, 40.0 * Lap, Lap, 30));
        }

        private static StationLadderStay Stay(double fromLap, double toLap, double hold = 0.0) => new StationLadderStay
        {
            StationPid = 7, StartUT = fromLap * Lap, EndUT = toLap * Lap, LapSeconds = Lap, SpanSeconds = 50.0 * Lap, HoldUT = hold * Lap
        };

        [Theory]
        [InlineData(1.0, 5.0, 0.0, "1..5")]
        [InlineData(1.0, 12.0, 0.0, "1..10")] // where the tug leaves is in no part
        [InlineData(12.0, 26.0, 0.0, "12..14")]
        [InlineData(13.5, 26.0, 0.0, "13.5..14 hold 13.75")]
        [InlineData(13.5, 14.3, 13.9, "13.5..14 hold 13.75")]
        [InlineData(13.5, 14.3, 0.0, "13.5..14")]
        [InlineData(16.0, 26.0, 0.0, "")]
        public void ADockedWait_KeepsThePartNoOtherShipFliesIn(double from, double to, double hold, string expected)
        {
            ATugLeavesInTheOrbitAndComesBack();
            StationLadderStay stay = MissionLoopUnitBuilder.StayBeside(Stay(from, to, hold), Read());
            string At(double ut) => (ut / Lap).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(expected, !stay.IsSet ? "" : At(stay.StartUT) + ".." + At(stay.EndUT) + (stay.HoldsClock ? " hold " + At(stay.HoldUT) : ""));
            Assert.Equal(Stay(from, to, hold), MissionLoopUnitBuilder.StayBeside(Stay(from, to, hold), null));
        }

        [Fact]
        public void ALineInTheLog_NamesTheShipAndTheParts()
        {
            Section(Row("kerbal", 5.0, 7.5), SegmentEnvironment.ExoBallistic, 5.0, 7.5);
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(0.0, 40.0 * Lap), [1] = new GhostPlaybackLogic.LoopUnit.MemberWindow(5.0 * Lap, 7.5 * Lap)
            };
            var notes = new List<string>();
            LapsBesideOtherShips.Read(rows, windows, new HashSet<int> { 0 }, branches, _ => Mu)
                .FreeParts(ReaimLoiterCompressor.DetectRuns(rows[0].OrbitSegments, _ => Mu), rows[0].OrbitSegments, notes);
            string note = Assert.Single(notes);
            Assert.StartsWith("laps round Mun 0..", note);
            Assert.EndsWith("beside kerbal", note);
            Assert.Contains("laps=5; ", note);
        }
    }
}
