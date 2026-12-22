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
    /// The pre-flight model of harness lane V18T (todo V18T-REAIM-STATION-TIMED-ROUTE), over the
    /// committed `depot-route-recorded` fixture. Since the looped station dock work (#3150) the
    /// depot route's backing mission launches only when the live `Depot` is inside its phase
    /// tolerance, and a seam `TimeJump` is an epoch-shift jump that freezes every vessel, so a
    /// jump of D seconds leaves the Depot D seconds behind its natural motion. The lane jumps by
    /// whole Depot orbits plus 5 s (`deltaSeconds`), which leaves the Depot's phase 5 s behind the
    /// fixture's whatever time the scene spends between steps, the middle of the band in which the
    /// fixture's first launch (22969.67) still stands; this class pins that such a jump keeps the
    /// route live at the Tracking Station arrival, with the route member the lane pins
    /// (recIndex 21, `a85a7ae0`) inside its loop window and sampled from a recorded orbit segment,
    /// and that the old absolute targets (38600, 50200) do not.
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
                DepotAsSaved = depot,
                DepotPeriod = 2.0 * Math.PI * Math.Sqrt(a * a * a / StationMeetingPointTests.KerbinMu),
            };
        }

        /// <summary>
        /// The Tracking Station startup read at <paramref name="arrivalUT"/> after the jumps froze
        /// the Depot for <paramref name="frozenSeconds"/> in all: the backing mission built the way
        /// <c>GhostMapPresence.BuildStartupTrackingStationLoopUnits</c> builds it, its live view, and
        /// the arrival member's sample UT and orbit source.
        /// </summary>
        private static Arrival Evaluate(Model m, double frozenSeconds, double arrivalUT)
        {
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            // An epoch-shift jump keeps position and velocity: the Depot is where natural motion
            // would have put it frozenSeconds earlier.
            L.SetStation(m.Fixture, DepotPid, m.DepotPeriod, -frozenSeconds, m.DepotAsSaved);

            Mission mission = RouteBackingMission.BuildMission(m.Route, arrivalUT);
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { m.Fixture.Tree }, m.Fixture.Committed,
                LoopTiming.DefaultLoopIntervalSeconds, m.Fixture.Source,
                ParsekSettings.LandingBodyAlignmentMode, false)
                .WithFallCopies();
            Assert.Equal(1, set.Count);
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

        private static string Fmt(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private void Report(string label, double frozen, double arrivalUT, Arrival a)
        {
            output.WriteLine(label + " frozen=" + Fmt(frozen) + " arrivalUT=" + Fmt(arrivalUT)
                + " live=" + a.Live + " phaseAnchor=" + Fmt(a.PhaseAnchorUT) + " eff=" + Fmt(a.EffUT)
                + " hidden=" + a.Hidden + " segment=[" + Fmt(a.SegmentStartUT) + "," + Fmt(a.SegmentEndUT) + "]");
        }

        private static string SpecPath()
            => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "scenarios", "V18T-depot-route-ts-arrival.toml"));

        /// <summary>The lane's seam TimeJump deltas, read off the committed spec (uncommented
        /// step lines only), so a re-aimed jump that leaves the band reds here before a flight.</summary>
        private static List<double> SpecJumpDeltas()
        {
            var deltas = new List<double>();
            var re = new System.Text.RegularExpressions.Regex(
                "^\\s*\\{\\s*cmd\\s*=\\s*\"TimeJump\",\\s*args\\s*=\\s*\\{\\s*(\\w+)\\s*=\\s*\"([^\"]+)\"");
            foreach (string line in File.ReadAllLines(SpecPath()))
            {
                var m = re.Match(line);
                if (!m.Success)
                    continue;
                Assert.True(m.Groups[1].Value == "deltaSeconds",
                    "V18T's TimeJumps must be deltaSeconds jumps (an absolute ut target moves the Depot's phase by the scene time): " + line.Trim());
                deltas.Add(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
            }
            return deltas;
        }

        // catches: a V18T jump shape whose total freeze puts the frozen Depot outside the
        // station-timed launch band, so the Tracking Station creates no route ghost (the
        // 2026-12-13 failure: the absolute 38600 / 50200 targets).
        [Fact]
        public void LaneJumps_KeepTheRouteLiveAtTheTrackingStationArrival()
        {
            Model m = LoadModel();
            if (m == null) { output.WriteLine("SKIP: " + Leaf + " fixture not found"); return; }
            double saveUT = m.Fixture.SaveUT;
            List<double> deltas = SpecJumpDeltas();
            Assert.Equal(2, deltas.Count);
            double frozen = deltas.Sum();
            double remainder = frozen - Math.Round(frozen / m.DepotPeriod) * m.DepotPeriod;
            output.WriteLine("depotPeriod=" + Fmt(m.DepotPeriod) + " frozen=" + Fmt(frozen)
                + " stationLagBeyondWholeOrbits=" + Fmt(remainder));

            // The scene time moves the arrival, never the Depot's phase; the margin cells move the
            // phase both ways by MarginSeconds around the lane's own value.
            foreach (double scene in SceneSeconds)
            {
                double arrivalUT = saveUT + scene + frozen;
                AssertArrives(m, "lane scene=" + Fmt(scene), frozen, arrivalUT, saveUT);
            }
            foreach (double margin in new[] { -MarginSeconds, MarginSeconds })
            {
                double arrivalUT = saveUT + 3.0 + frozen;
                AssertArrives(m, "margin=" + Fmt(margin), frozen + margin, arrivalUT, saveUT);
            }
        }

        // The phase slack checked on each side of the lane's 5 s station lag. Measured around
        // whole orbits: the route is live with recIndex 21 drawn from the Depot 25 s behind to
        // 15 s ahead, and the fixture's own first launch (22969.67) stands from 22 s behind to
        // 15 s ahead; 17 s each way stays inside the second.
        private const double MarginSeconds = 17.0;

        private void AssertArrives(Model m, string label, double frozen, double arrivalUT, double saveUT)
        {
            Arrival a = Evaluate(m, frozen, arrivalUT);
            Report(label, frozen, arrivalUT, a);
            Assert.True(a.Live, label + ": the route unit must be live at the arrival");
            Assert.False(a.Hidden, label + ": recIndex 21 must be inside its loop window at the arrival");
            Assert.False(double.IsNaN(a.SegmentStartUT), label + ": recIndex 21 must sample inside a recorded orbit segment");
            Assert.True(a.PhaseAnchorUT < saveUT, label + ": the first launch is the fixture's own, before the save clock");
        }

        // catches: the model losing the failure it was written for. The old absolute targets
        // froze the Depot 14061.9 s, about 541 s off its phase, and the first accepted launch
        // moved past the arrival.
        [Fact]
        public void OldAbsoluteTargets_LeaveTheRouteNotLive()
        {
            Model m = LoadModel();
            if (m == null) { output.WriteLine("SKIP: " + Leaf + " fixture not found"); return; }
            double frozen = 50200.0 - m.Fixture.SaveUT;
            Arrival a = Evaluate(m, frozen, 50200.0);
            Report("old", frozen, 50200.0, a);
            Assert.False(a.Live);
            Assert.True(a.PhaseAnchorUT > 50200.0);
        }
    }
}
