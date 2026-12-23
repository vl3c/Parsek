using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;
using F = Parsek.Tests.DockBranchStationConstraintTests;
using L = Parsek.Tests.LoopedDockFlightFixTests;

namespace Parsek.Tests
{
    /// <summary>
    /// The pre-flight model of harness lane V18T, over the committed `depot-route-recorded`
    /// fixture: the pad-to-Depot route leaves on the first pass of the Depot after the load
    /// (<see cref="StationOverhead"/>, launch 37087.66), and the lane's two seam jumps (`TimeJump`,
    /// `deltaSeconds`) end while that run flies its parking orbit, with the route member the lane
    /// pins (recIndex 21, `a85a7ae0`) sampled from a recorded orbit segment. A `TimeJump` freezes
    /// every vessel, so the lane jumps by whole Depot orbits: the Depot ends each jump at the
    /// fixture's own phase and the launches keep their times.
    /// </summary>
    [Collection("Sequential")]
    public class DepotRouteStationTimedArrivalTests : IDisposable
    {
        private readonly ITestOutputHelper output;

        private const string Leaf = "depot-route-recorded";
        private const string BackingTree = "c9ef80ee91b34de2b3717a4fb8bd1226";
        private const uint DepotPid = 3620499050u;
        private const int ArrivalIndex = 21;
        private const string ArrivalRecording = "a85a7ae00da043c28e13fe221630ce85";

        // The time the flight scene spends before the first jump and between the two jumps (seam
        // steps, a few frames each). It moves the arrival UT, never the Depot's phase.
        private static readonly double[] SceneSeconds = { 0.5, 3.0, 15.0, 60.0 };

        public DepotRouteStationTimedArrivalTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        public void Dispose()
        {
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        internal struct Arrival
        {
            public bool Live;
            public double PhaseAnchorUT;
            public double EffUT;
            public bool Hidden;
            public double SegmentStartUT;
            public double SegmentEndUT;
        }

        private sealed class Model
        {
            public L.LoadedFixture Fixture;
            public Route Route;
            public long SavedCursor;
            public StationLiveOrbit DepotAsSaved;
            public double DepotPeriod;
        }

        private static Model LoadModel()
        {
            L.LoadedFixture f = L.Load(Leaf, BackingTree);
            if (f == null)
                return null;
            ConfigNode root = ConfigNode.Load(Path.Combine(F.FixtureDir(Leaf), "persistent.sfs"));
            ConfigNode routes = F.FindNodeWithChild(root, "ROUTES").GetNode("ROUTES");
            Route route = Route.DeserializeFrom(routes.GetNode("ROUTE"));
            Assert.NotNull(route);
            RecordingStore.AddCommittedTreeForTesting(f.Tree);
            Assert.True(f.Source.Live.TryGetValue(DepotPid, out StationLiveOrbit depot), "the Depot must be in the save");
            double a = depot.Elements.semiMajorAxis;
            return new Model
            {
                Fixture = f,
                Route = route,
                SavedCursor = route.LastObservedLoopCycleIndex,
                DepotAsSaved = depot,
                DepotPeriod = 2.0 * Math.PI * Math.Sqrt(a * a * a / StationMeetingPointTests.KerbinMu),
            };
        }

        /// <summary>
        /// The Tracking Station startup read at <paramref name="arrivalUT"/> after the jumps froze
        /// the Depot for <paramref name="frozenSeconds"/> in all: the backing mission built the way
        /// <c>GhostMapPresence.BuildStartupTrackingStationLoopUnits</c> builds it, its live view, and
        /// the arrival member's sample UT and orbit source. The route first ticks in flight, at the
        /// load and after the first jump, and keeps the chain it records there.
        /// </summary>
        private static Arrival Evaluate(Model m, double frozenSeconds, double arrivalUT, double firstJump)
        {
            m.Route.ClearLadderBase();
            m.Route.LastObservedLoopCycleIndex = m.SavedCursor;
            Tick(m, 0.0, m.Fixture.SaveUT + 0.5);
            Tick(m, firstJump, m.Fixture.SaveUT + 1.0 + firstJump);
            GhostPlaybackLogic.LoopUnitSet set = BuildUnits(m, frozenSeconds, arrivalUT);
            GhostPlaybackLogic.LoopUnit unit = set.UnitsByOwner.Values.Single();
            GhostPlaybackLogic.LoopUnitSet live = set.LiveAt(arrivalUT);

            Recording rec = m.Fixture.Committed[ArrivalIndex];
            Assert.Equal(ArrivalRecording, rec.RecordingId);
            double eff = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                ArrivalIndex, rec.StartUT, rec.EndUT, arrivalUT, live, out bool hidden);
            // The orbit segment the Tracking Station seeds the ghost from (source=Segment): a
            // recorded, not predicted, segment that covers the sample UT.
            OrbitSegment? covering = null;
            foreach (OrbitSegment seg in rec.OrbitSegments)
                if (!seg.isPredicted && seg.startUT <= eff && eff <= seg.endUT)
                    covering = seg;
            return new Arrival
            {
                Live = live.Count == 1,
                PhaseAnchorUT = unit.PhaseAnchorUT,
                EffUT = eff,
                Hidden = hidden,
                SegmentStartUT = covering?.startUT ?? double.NaN,
                SegmentEndUT = covering?.endUT ?? double.NaN,
            };
        }

        private static GhostPlaybackLogic.LoopUnitSet BuildUnits(Model m, double frozenSeconds, double ut)
        {
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            // An epoch-shift jump keeps position and velocity: the Depot is where natural motion
            // would have put it frozenSeconds earlier.
            L.SetStation(m.Fixture, DepotPid, m.DepotPeriod, -frozenSeconds, m.DepotAsSaved);

            Mission mission = RouteBackingMission.BuildMission(m.Route, ut);
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { m.Fixture.Tree }, m.Fixture.Committed,
                LoopTiming.DefaultLoopIntervalSeconds, m.Fixture.Source,
                ParsekSettings.LandingBodyAlignmentMode, false)
                .WithFallCopies();
            Assert.Equal(1, set.Count);
            return set;
        }

        private static void Tick(Model m, double frozenSeconds, double ut)
            => RouteOrchestrator.ReconcileCursorClock(
                m.Route, BuildUnits(m, frozenSeconds, ut).UnitsByOwner.Values.Single(), ut);

        private static string Fmt(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private void Report(string label, double frozen, double arrivalUT, Arrival a)
        {
            output.WriteLine(label + " frozen=" + Fmt(frozen) + " arrivalUT=" + Fmt(arrivalUT)
                + " live=" + a.Live + " phaseAnchor=" + Fmt(a.PhaseAnchorUT) + " eff=" + Fmt(a.EffUT)
                + " hidden=" + a.Hidden + " segment=[" + Fmt(a.SegmentStartUT) + "," + Fmt(a.SegmentEndUT) + "]");
        }

        private static string SpecPath(string spec)
            => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "scenarios", spec));

        /// <summary>The lane's seam TimeJump deltas, read off the committed spec (uncommented
        /// step lines only), so a re-aimed jump that leaves the band reds here before a flight.</summary>
        private static List<double> SpecJumpDeltas(string spec = "V18T-depot-route-ts-arrival.toml")
        {
            var deltas = new List<double>();
            var re = new System.Text.RegularExpressions.Regex(
                "^\\s*\\{\\s*cmd\\s*=\\s*\"TimeJump\",\\s*args\\s*=\\s*\\{\\s*(\\w+)\\s*=\\s*\"([^\"]+)\"");
            foreach (string line in File.ReadAllLines(SpecPath(spec)))
            {
                var m = re.Match(line);
                if (!m.Success)
                    continue;
                Assert.True(m.Groups[1].Value == "deltaSeconds",
                    spec + ": its TimeJumps must be deltaSeconds jumps (an absolute ut target moves the Depot's phase by the scene time): " + line.Trim());
                deltas.Add(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
            }
            return deltas;
        }

        // The first launch after the load: the Depot's thirteenth pass since the recorded flight.
        private const double FirstLaunchUT = 37087.66;

        // catches: a V18T jump shape that ends before the launch, past the parking orbit or, by a
        // Depot left out of phase, on another launch, so the Tracking Station draws no route ghost
        // where the lane looks for it.
        [Fact]
        public void LaneJumps_EndInsideTheRunThatLeftOnTheFirstPass()
        {
            Model m = LoadModel();
            Assert.True(m != null, "the committed " + Leaf + " fixture is missing");
            double saveUT = m.Fixture.SaveUT;
            List<double> deltas = SpecJumpDeltas();
            Assert.Equal(2, deltas.Count);
            double frozen = deltas.Sum();
            foreach (double delta in deltas)
                Assert.InRange(delta - Math.Round(delta / m.DepotPeriod) * m.DepotPeriod, -0.01, 0.01);

            // The scene time moves the arrival, never the Depot's phase; the margin cells move the
            // phase both ways by MarginSeconds.
            foreach (double scene in SceneSeconds)
                AssertArrives(m, "lane scene=" + Fmt(scene), frozen, saveUT + scene + frozen, deltas[0]);
            foreach (double margin in new[] { -MarginSeconds, MarginSeconds })
                AssertArrives(m, "margin=" + Fmt(margin), frozen + margin, saveUT + 3.0 + frozen, deltas[0]);
        }

        private const double MarginSeconds = 17.0;

        private void AssertArrives(Model m, string label, double frozen, double arrivalUT, double firstJump)
        {
            Arrival a = Evaluate(m, frozen, arrivalUT, firstJump);
            Report(label, frozen, arrivalUT, a);
            Assert.True(a.Live, label + ": the route unit must be live at the arrival");
            Assert.False(a.Hidden, label + ": recIndex 21 must be inside its loop window at the arrival");
            Assert.False(double.IsNaN(a.SegmentStartUT), label + ": recIndex 21 must sample inside a recorded orbit segment");
            Assert.Equal(FirstLaunchUT, a.PhaseAnchorUT, 2);
            // Well inside the parking orbit, on both sides.
            Assert.InRange(a.EffUT, a.SegmentStartUT + 1000.0, a.SegmentEndUT - 1000.0);
        }

        // catches: LSD-19's jump or waits outside the stretches they are for: the transfer orbit
        // at the first look, the closing burns at the second, the dock between the last two waits.
        [Fact]
        public void LaneLsd19_LooksAtTheTransferOrbitTheApproachAndTheDock()
        {
            const string spec = "LSD-19-route-ground-launch-turned.toml";
            Model m = LoadModel();
            Assert.True(m != null, "the committed " + Leaf + " fixture is missing");
            double jump = Assert.Single(SpecJumpDeltas(spec));
            Assert.Equal(6.0 * m.DepotPeriod, jump, 2);
            Arrival orbit = Evaluate(m, jump, m.Fixture.SaveUT + 3.0 + jump, jump);
            Report("orbit look", jump, m.Fixture.SaveUT + 3.0 + jump, orbit);
            Assert.True(orbit.Live);
            Assert.Equal(FirstLaunchUT, orbit.PhaseAnchorUT, 2);
            Assert.Equal(15030.99, orbit.SegmentStartUT, 2);
            Assert.Equal(17208.72, orbit.SegmentEndUT, 2);

            List<double> waits = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(SpecPath(spec)),
                    "cmd = \"WarpToUT\",\\s*args = \\{ ut = \"([0-9.]+)\"")
                .Cast<System.Text.RegularExpressions.Match>()
                .Select(x => double.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
            Assert.Equal(3, waits.Count);
            double offset = orbit.PhaseAnchorUT - 1420.246738452149;
            double dockUT = offset + m.Route.RecordedDockUT;
            Assert.Equal(53145.66, dockUT, 2);
            Assert.InRange(waits[0] - offset, 17208.72 + 20.0, 17478.25 - 60.0);
            Assert.InRange(waits[1], waits[0], dockUT - 10.0);
            Assert.InRange(waits[2], dockUT + 4.0, dockUT + 60.0);
        }

        // catches: a run under way dropped or moved when the Depot is no longer where the launch
        // expected it (a jump of half a lap): the ship left, and it arrives.
        [Fact]
        public void ARunUnderWay_KeepsItsLaunch_WhenTheDepotFallsBehind()
        {
            Model m = LoadModel();
            Assert.True(m != null, "the committed " + Leaf + " fixture is missing");
            double frozen = 4.5 * m.DepotPeriod;
            Arrival a = Evaluate(m, frozen, m.Fixture.SaveUT + 3.0 + frozen, m.DepotPeriod);
            Report("half a lap", frozen, m.Fixture.SaveUT + 3.0 + frozen, a);
            Assert.True(a.Live);
            Assert.Equal(FirstLaunchUT, a.PhaseAnchorUT, 2);
        }
    }
}
