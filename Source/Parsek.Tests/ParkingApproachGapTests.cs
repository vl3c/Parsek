using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// A looped landing after a park around the Sun whose arrival no descent trigger times (todo
    /// REAIM-PARKING-APPROACH-GAPS): the clock plays the landing at its recorded times, so the drawn
    /// approach has to stand there too. Built on the committed <c>duna-park-recorded</c> through the real
    /// builder and the real resolver, over stock bodies.
    /// </summary>
    [Collection("Sequential")]
    public class ParkingApproachGapTests : IDisposable
    {
        private const string Fixture = "duna-park-recorded";
        private const int LastWindow = 20;
        private const double FastDunaOrbitPeriod = 30500000.0;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> logLines = new List<string>();
        private readonly ITestOutputHelper output;

        public ParkingApproachGapTests(ITestOutputHelper output)
        {
            this.output = output;
            Quiet();
            RecordingStore.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
            ReaimPlaybackResolver.Shared.ResetForTesting();
        }

        public void Dispose()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static void Quiet()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
        }

        private void CaptureLog()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        // The capture orbit becomes one long ellipse the ship leaves before it has gone round once.
        private static void LandOnTheFirstPass(List<Recording> committed, int tmIndex)
        {
            Recording tm = committed[tmIndex];
            Func<OrbitSegment, OrbitSegment> widen = s =>
            {
                if (s.bodyName == "Duna" && s.eccentricity < 1.0) { s.semiMajorAxis = 3.5e6; s.eccentricity = 0.9; }
                return s;
            };
            for (int i = 0; i < tm.OrbitSegments.Count; i++)
                tm.OrbitSegments[i] = widen(tm.OrbitSegments[i]);
            foreach (TrackSection sec in tm.TrackSections.Where(x => x.checkpoints != null))
                for (int i = 0; i < sec.checkpoints.Count; i++)
                    sec.checkpoints[i] = widen(sec.checkpoints[i]);
        }

        private static void SlowDuna(StockReaimBodies stock, double periodSeconds)
        {
            Orbit o = stock["Duna"].orbit;
            double t = periodSeconds / (2.0 * Math.PI);
            stock["Duna"].orbitDriver.orbit = new Orbit(o.inclination, o.eccentricity,
                Math.Pow(OrbitArrivalTurnFixtureTests.SunMu * t * t, 1.0 / 3.0),
                o.LAN, o.argumentOfPeriapsis, o.meanAnomalyAtEpoch, o.epoch, stock["Sun"]);
        }

        /// <summary>
        /// Red before the fix. Landing on the first pass (the recorded speed, no parking revolution at Duna):
        /// the approach orbits ended 2,860,033 s before the descent started, with nothing to draw between.
        /// A flight faster than the estimate: the drawn transfer stopped at the recorded arrival, short of
        /// Duna by the rest of the longer flight it was solved for. In windows 0 to 20 the transfer now ends
        /// at Duna, where the recorded approach begins, and the approach ends where the descent starts.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void NoTrigger_TheTransferReachesDuna_AndTheApproachRunsToTheDescent(bool fast)
        {
            using (var stock = new StockReaimBodies())
            {
                IBodyInfo bodies = fast
                    ? new ArrivalHoldEveryLandingTests.StretchedDunaBodies(FastDunaOrbitPeriod)
                    : (IBodyInfo)new OrbitArrivalTurnFixtureTests.RotatingStockBodies(gameYears: true);
                if (fast)
                    SlowDuna(stock, FastDunaOrbitPeriod);
                int tm = OrbitArrivalTurnFixtureTests.BuildUnit(Fixture, null, bodies).TransferMemberIndex;
                CaptureLog();
                var bad = new List<string>();
                OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(Fixture,
                    committed =>
                    {
                        if (fast) ArrivalHoldEveryLandingTests.ReshapeDunaParkArrival(committed, tm, bodies);
                        else LandOnTheFirstPass(committed, tm);
                    }, bodies);
                Assert.True(u.Plan.DepartedFromHeliocentricPark);
                Assert.False(u.Unit.HasDescentTrigger);

                Recording member = u.Committed[tm];
                double seam = member.OrbitSegments.Where(s => !s.isPredicted && s.bodyName == "Duna").Max(s => s.endUT);
                ReaimMemberKey key = u.Unit.ResolveReaimMemberKey(member.RecordingId, member.OrbitSegments);
                CelestialBody sun = stock["Sun"], duna = stock["Duna"];
                for (int w = 0; w <= LastWindow; w++)
                {
                    string at = "w" + w.ToString(IC);
                    Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                        key, member.OrbitSegments, u.Plan, u.Schedule, w,
                        out List<OrbitSegment> segs, out long _), at);
                    OrbitSegment transfer = segs.Last(s => s.bodyName == "Sun");
                    Assert.Equal(u.Plan.RecordedDepartureUT, transfer.startUT);
                    Vector3d end = new Orbit(transfer.inclination, transfer.eccentricity, transfer.semiMajorAxis,
                            transfer.longitudeOfAscendingNode, transfer.argumentOfPeriapsis,
                            transfer.meanAnomalyAtEpoch, transfer.epoch, sun)
                        .getRelativePositionAtUT(transfer.endUT);
                    double live = u.Schedule.DepartureUTForWindow(w) + transfer.endUT - transfer.startUT;
                    double miss = (end - duna.orbit.getRelativePositionAtUT(live)).magnitude;
                    List<OrbitSegment> approach = segs.Where(s => s.bodyName == "Duna" && !s.isPredicted).ToList();
                    double seamGap = approach.First().startUT - transfer.endUT, early = seam - approach.Last().endUT;
                    // The recorded approach itself starts 0.1 s after the recorded arrival.
                    if (miss > 0.05 * duna.sphereOfInfluence || Math.Abs(seamGap) > 1.0 || Math.Abs(early) > 1e-6)
                        bad.Add(at + ": the transfer ends " + miss.ToString("F0", IC) + " m from Duna, the approach starts "
                            + seamGap.ToString("F1", IC) + " s later and ends " + early.ToString("F1", IC) + " s before the descent");
                    Assert.True(transfer.eccentricity < 0.5, at + ": e=" + transfer.eccentricity.ToString("R", IC));
                }
                Assert.True(bad.Count == 0, string.Join("\n", bad));
                Assert.Contains(logLines, l => l.Contains("parking path keeps the recorded flight time dest=Duna"));
                Assert.Equal(LastWindow + 1, logLines.Count(l => l.Contains("[parking; recorded tof used]")
                    && l.Contains("captureShift=0s")));
            }
        }

        // Lane M2's cell (ParkingApproachInGameTest), over the same conics as the committed flight.
        // catches: a cell the old flight time would pass, and constants that drift from the fixture.
        [Fact]
        public void TheInGameCell_MeasuresTheApproachUpToTheDescent()
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                InGameTests.ParkingApproachInGameTest.Measured m =
                    InGameTests.ParkingApproachInGameTest.MeasureWindows(stock["Kerbin"], stock["Duna"], true);
                InGameTests.ParkingApproachInGameTest.Measured control =
                    InGameTests.ParkingApproachInGameTest.MeasureWindows(stock["Kerbin"], stock["Duna"], false);
                output.WriteLine(m.Detail + "\ncontrol" + control.Detail);
                Assert.Equal(InGameTests.ParkingApproachInGameTest.Windows, m.Resolved);
                Assert.Equal(InGameTests.ParkingApproachInGameTest.Windows, m.OnRecordedTime);
                Assert.InRange(m.WorstMissMeters, 0.0, 0.05 * stock["Duna"].sphereOfInfluence);
                Assert.InRange(m.WorstSeamSeconds, 0.0, 0.5);
                Assert.InRange(m.WorstEarlySeconds, 0.0, 1e-3);
                Assert.Equal(0, control.OnRecordedTime);
                Assert.InRange(control.LeastEarlySeconds, 2.8e6, 2.9e6);
            }
        }

        [Fact]
        public void RecordedFlightTimeFirst_ThenTodaysList()
        {
            IReadOnlyList<double> today = ReaimTofSearch.BuildParkingCandidateTofs(100.0, 0.05);
            IReadOnlyList<double> got = ReaimTofSearch.BuildParkingCandidateTofsRecordedFirst(144.0, 100.0, 0.05);
            Assert.Equal(144.0, got[0]);
            Assert.Equal(today, got.Skip(1));
            Assert.Equal(today, ReaimTofSearch.BuildParkingCandidateTofsRecordedFirst(double.NaN, 100.0, 0.05));
        }

        [Theory]
        [InlineData(6.0, 1.0, 1.0, true)]
        [InlineData(6.3, 1.0, 1.0, false)]
        [InlineData(1.0, -1.0, 1.0, false)]
        [InlineData(double.NaN, 1.0, 1.0, false)]
        [InlineData(1.0, 1.0, double.NaN, false)]
        public void UnderOneRevolution(double flight, double sma, double mu, bool expected)
            => Assert.Equal(expected, ReaimWindowPlanner.IsUnderOneRevolution(flight, sma, mu));
    }
}
