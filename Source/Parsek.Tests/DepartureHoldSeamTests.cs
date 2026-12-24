using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.MapRender;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Where a loop ship waits out its early launch, and when it leaves the launch planet's sphere:
    /// the real unit clock over the committed flights, each frame fed to the crossing census the lanes read
    /// (<see cref="SeamCrossingTracker"/>) with stock orbits for positions. The ship must stay with the
    /// planet while it waits and cross at the departure instant with no gap; with the departure turn off the
    /// same frames must show the jump, or the lanes' clean line proves nothing.
    /// </summary>
    [Collection("Sequential")]
    public class DepartureHoldSeamTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;

        public DepartureHoldSeamTests(ITestOutputHelper output)
        {
            this.output = output;
            Reset();
        }

        public void Dispose()
        {
            Reset();
            GroundLaunch.OffForTesting = false;
        }

        private static void Reset()
        {
            GroundLaunch.OffForTesting = true; // the wait before the edge, which a start whose hour cannot turn it keeps
            OrbitDepartureTurn.SwitchOffForTesting = false;
            ReaimPlaybackResolver.FoldPolicyForTesting = null;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            OptimizerRepeatPassSweepTests.Reset();
        }

        private sealed class StockGeometry : SeamCrossingTracker.IGeometry
        {
            private readonly Func<string, CelestialBody> stock;
            internal StockGeometry(Func<string, CelestialBody> stock) { this.stock = stock; }

            internal Vector3d Place(OrbitSegment s, double readUT, double liveUT)
            {
                CelestialBody body = stock(s.bodyName);
                Vector3d p = new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                    s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body).getRelativePositionAtUT(readUT);
                return s.bodyName == "Sun" ? p : p + body.orbit.getRelativePositionAtUT(liveUT);
            }

            public bool TryGapMeters(OrbitSegment oldConic, double oldReadUT, OrbitSegment newConic, double newReadUT,
                double liveUT, out double meters)
            {
                meters = (Place(oldConic, oldReadUT, liveUT) - Place(newConic, newReadUT, liveUT)).magnitude;
                return true;
            }

            public double SoiRadius(string bodyName)
                => bodyName == "Sun" ? double.PositiveInfinity : stock(bodyName).sphereOfInfluence;
            public double PhaseLockAllowance(string bodyName, double shift) => 0.0;
            public bool TryNextRecording(string recId, out string nextRecId, out IReadOnlyList<OrbitSegment> legs)
            { nextRecId = null; legs = null; return false; }
        }

        private sealed class Loop
        {
            internal GhostPlaybackLogic.LoopUnit Unit;
            internal Recording Transfer;
            internal Func<string, CelestialBody> Stock;
            internal ReaimMissionPlan Plan => Unit.ReaimPlan.Value;
            internal double Departure(long window) => Unit.ReaimSchedule.Value.DepartureUTForWindow(window);
            internal double Advance(long window) => Unit.LaunchHoldEngaged
                ? GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(Unit.PhaseAnchorUT, Unit.SpanStartUT, window,
                    Unit.CadenceSeconds, Unit.LaunchBodyRotationPeriodSeconds, Unit.ArrivalTurnSource)
                : 0.0;

            internal List<OrbitSegment> Legs(long window)
            {
                Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                    Unit.ResolveReaimMemberKey(Transfer.RecordingId, Transfer.OrbitSegments), Transfer.OrbitSegments,
                    Plan, Unit.ReaimSchedule.Value, window, out List<OrbitSegment> segs, out _), "window " + window + " faithful");
                return segs;
            }

            // The leg a reader draws at one live instant, and the loop time it is read at.
            internal OrbitSegment Drawn(double live, out double loopUT, out long window)
            {
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, live, out loopUT, out window));
                List<OrbitSegment> legs = Legs(window);
                int i = TrajectoryMath.FindOrbitSegmentIndex(legs, loopUT);
                Assert.True(i >= 0, "nothing drawn at " + live.ToString("R", IC));
                return legs[i];
            }

            // How far the drawn ship is from the launch planet, in its spheres of influence.
            internal double PlanetDistance(double live)
            {
                OrbitSegment leg = Drawn(live, out double loopUT, out _);
                CelestialBody planet = Stock(Plan.LaunchBody);
                return (new StockGeometry(Stock).Place(leg, loopUT, live)
                    - planet.orbit.getRelativePositionAtUT(live)).magnitude / planet.sphereOfInfluence;
            }

            internal List<SeamCrossingTracker.Crossing> Fly(double fromUT, double toUT, double step, out string census)
            {
                var tracker = new SeamCrossingTracker(new StockGeometry(Stock));
                var found = new List<SeamCrossingTracker.Crossing>();
                for (double live = fromUT; live <= toUT; live += step)
                {
                    OrbitSegment leg = Drawn(live, out double loopUT, out long window), conic = leg;
                    conic.epoch += live - loopUT;
                    tracker.Observe(new SeamCrossingTracker.Sample
                    {
                        Pid = 7, RecId = Transfer.RecordingId, Cycle = "u" + window.ToString(IC), HeadUT = loopUT,
                        Shift = live - loopUT, Conic = conic, Seed = leg, OnConic = true, Reaimed = true,
                        Segments = Transfer.OrbitSegments,
                    }, found);
                }
                census = tracker.FormatCensus();
                return found;
            }
        }

        private Loop Load(StockReaimBodies stock, string fixture, double anchor, bool turn)
        {
            Reset();
            GroundLaunch.OffForTesting = true; // the wait before the edge
            ParsekLog.SuppressLogging = true;
            OrbitDepartureTurn.SwitchOffForTesting = !turn;
            return new Loop { Unit = DepartureTurnLaneSyncTests.Unit(fixture, anchor, out Recording t), Transfer = t, Stock = n => stock[n] };
        }

        // The loop as the game flies it: every window its own path.
        private Loop LoadLane(LoopWorld world, string fixture, double anchor, bool turn)
        {
            Reset();
            ParsekLog.SuppressLogging = true;
            GroundLaunch.OffForTesting = !turn;
            OrbitDepartureTurn.SwitchOffForTesting = !turn;
            return new Loop { Unit = DepartureTurnLaneSyncTests.Unit(fixture, anchor, out Recording t, bodies: world.Bodies), Transfer = t, Stock = n => world[n] };
        }

        // The lanes' flights: V10, V12A, V2 (V3R), V3L, V11A, V13A, V3L2 (V8's passes the Mun and is never turned),
        // and one more flight with samples 32 to 30 s before the edge (duna-ike).
        public static IEnumerable<object[]> Flights() => new[]
        {
            new object[] { "dres-orbit-recorded", 0.0 }, new object[] { "eeloo-orbit-recorded", 0.0 },
            new object[] { "duna-direct-recorded", 0.0 }, new object[] { "eve3-landing-stock", 149661400.0 },
            new object[] { "moho-orbit-recorded", 0.0 }, new object[] { "jool-orbit-recorded", 0.0 },
            new object[] { "duna-direct-landing-recorded", 0.0 }, new object[] { "duna-ike-recorded", 0.0 },
        };

        // catches: a ship that leaves the planet when its wait starts (the clock standing on the sphere
        // exit itself reads the Sun leg), or a wait that moves the departure.
        [Theory]
        [MemberData(nameof(Flights))]
        public void ATurnedShip_WaitsWithThePlanet_AndCrossesAtTheDeparture(string fixture, double anchor)
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                Loop loop = Load(stock, fixture, anchor, turn: true);
                int turned = 0;
                for (long w = 0; w < 4; w++)
                {
                    double d = loop.Departure(w), advance = loop.Advance(w), psi = loop.Unit.ArrivalTurnSource?.LaunchTurnDegrees(w) ?? 0.0;
                    if (psi == 0.0)
                    {
                        output.WriteLine(fixture + " w" + w + " not turned");
                        continue;
                    }
                    turned++;
                    double lead = OrbitDepartureTurn.LaunchHoldLeadSeconds;
                    Assert.Equal(loop.Plan.RecordedSoiExitUT - lead, loop.Plan.DepartureTurnHoldUT, 6);
                    var far = new List<string>();
                    foreach (double at in new[] { d - advance - lead - 30.0, d - advance - lead + 1.0, d - advance * 0.5, d - lead - 1.0, d - 1.0 })
                    {
                        Assert.Equal(loop.Plan.LaunchBody, loop.Drawn(at, out double loopUT, out long window).bodyName);
                        Assert.Equal(w, window);
                        double dist = loop.PlanetDistance(at);
                        far.Add(dist.ToString("F5", IC));
                        Assert.InRange(dist, 0.99, 1.001);
                        // Never nearer to the leg's end than one refresh of the map's live window.
                        if (at > d - advance - lead && at < d - lead)
                            Assert.Equal(lead, loop.Plan.RecordedSoiExitUT - loopUT, 3);
                    }
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(loop.Unit, d - lead - 1.0, loop.Plan.RecordedSoiExitUT, out double exitLive));
                    Assert.InRange(exitLive - d, -0.05, 0.05);
                    SeamCrossingTracker.Crossing c = Assert.Single(loop.Fly(d - 45.0, d + 45.0, 0.5, out string census));
                    output.WriteLine(fixture + " w" + w + " psiD=" + psi.ToString("F2", IC) + " wait=" + advance.ToString("F1", IC)
                        + " planet distance " + string.Join(" ", far) + " | " + SeamCrossingTracker.FormatCrossing(c) + " | " + census);
                    Assert.Equal(SeamCrossingTracker.VerdictClean, c.Verdict);
                    Assert.InRange(c.Ratio, 0.0, 0.005);
                    // The whole wait in one piece: nothing else changes body.
                    Assert.Single(loop.Fly(d - advance - lead - 100.0, d + 100.0, 20.0, out _));
                }
                Assert.True(turned > 0, "no turned window");
            }
        }

        // The lanes' control: without the turn the same step shows the jump (a snapped launch, which has no
        // wait), or no crossing at all (a held launch reads the Sun leg from the start of its own wait, a
        // jump there), so either way the required clean line is missing.
        [Theory]
        [MemberData(nameof(Flights))]
        [InlineData("eve-orbit-recorded", 0.0)]
        public void WithTheTurnOff_TheSameStepIsNotClean(string fixture, double anchor)
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                Loop loop = Load(stock, fixture, anchor, turn: false);
                double d = loop.Departure(0), advance = loop.Advance(0);
                List<SeamCrossingTracker.Crossing> at = loop.Fly(d - 45.0, d + 45.0, 0.5, out _);
                string text = string.Join(" ", at.Select(c => SeamCrossingTracker.FormatCrossing(c)));
                output.WriteLine(fixture + " held=" + loop.Unit.LaunchHoldEngaged + " wait=" + advance.ToString("F1", IC) + " at D: " + text);
                if (advance > 0.0)
                {
                    Assert.Empty(at);
                    at = loop.Fly(d - advance - 45.0, d - advance + 45.0, 0.5, out _);
                    output.WriteLine("  at the wait's start: " + string.Join(" ", at.Select(c => SeamCrossingTracker.FormatCrossing(c))));
                }
                SeamCrossingTracker.Crossing jump = Assert.Single(at);
                Assert.Equal(SeamCrossingTracker.VerdictJump, jump.Verdict);
                if (!(advance > 0.0))
                    Assert.InRange(jump.Ratio, 0.5, 2.0);
            }
        }

        // The lanes' own warp steps, flown over the real unit clock two frames to a stop: what the crossing and
        // bend lines read at those steps, against every pattern the spec requires and forbids. A lane may
        // read its first departure and its first bend and nothing else of cycle 0 before the arrival. V8's ship
        // never turns: its departure line is the one jump, at the end of its wait beside Kerbin.
        [Theory]
        [InlineData("V10-dres-loop-arrival.toml", "dres-orbit-recorded", true)]
        [InlineData("V11A-moho-loop-arrival.toml", "moho-orbit-recorded", true)]
        [InlineData("V12A-eeloo-loop-arrival.toml", "eeloo-orbit-recorded", true)]
        [InlineData("V13A-jool-loop-arrival.toml", "jool-orbit-recorded", true)]
        [InlineData("V8-eve-player-loop.toml", "eve-orbit-recorded", false)]
        public void TheLanesSteps_ReadTheLinesTheSpecRequires(string specName, string fixture, bool turned)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(specName);
            Assert.Contains("fixtures/saves/" + fixture + "\"", spec);
            string[] Mine(string list) => DepartureTurnLaneSyncTests.Patterns(spec, list)
                .Where(p => p.StartsWith("seam-crossing ", StringComparison.Ordinal) || p.StartsWith("seam-join ", StringComparison.Ordinal)
                    || p.StartsWith("from=", StringComparison.Ordinal)).ToArray();
            string[] required = Mine("required"), forbidden = Mine("forbidden");
            Assert.Equal(turned ? 3 : 2, required.Length);
            Assert.Equal(turned ? 2 : 1, forbidden.Length);
            using (LoopWorld world = LoopWorld.StockAsTheGameReadsIt())
            {
                foreach (bool turn in new[] { true, false })
                {
                    Loop loop = LoadLane(world, fixture, 0.0, turn);
                    var tracker = new SeamCrossingTracker(new StockGeometry(loop.Stock));
                    var crossings = new List<SeamCrossingTracker.Crossing>();
                    var said = new List<string>();
                    double at = double.NaN, arrival = LiveOf(loop, loop.Plan.RecordedArrivalUT, loop.Departure(0) + 1.0);
                    OrbitSegment? last = null;
                    void Frame(double live)
                    {
                        if (!GhostPlaybackLogic.TryComputeUnitLoopUT(loop.Unit, live, out double loopUT, out long window) || window != 0)
                            return;
                        List<OrbitSegment> legs = loop.Legs(0);
                        int i = TrajectoryMath.FindOrbitSegmentIndex(legs, loopUT);
                        if (i < 0)
                            return;
                        OrbitSegment seed = legs[i], conic = last ?? seed; // the orbit follows its seed a frame late
                        last = seed;
                        conic.epoch += live - loopUT;
                        crossings.Clear();
                        tracker.Observe(new SeamCrossingTracker.Sample
                        {
                            Pid = 7, RecId = loop.Transfer.RecordingId, Cycle = "u0", HeadUT = loopUT, Shift = live - loopUT,
                            Conic = conic, Seed = seed, OnConic = true, Reaimed = true, Segments = loop.Transfer.OrbitSegments,
                        }, crossings);
                        said.AddRange(crossings.Select(c => SeamCrossingTracker.FormatCrossing(c)));
                        if (crossings.Count > 0)
                            said.Add(tracker.FormatCensus());
                        if (tracker.TryGetJoin(out SeamCrossingTracker.Join j))
                            said.Add(SeamCrossingTracker.FormatJoin(j));
                    }
                    foreach (Match m in Regex.Matches(spec, @"\n  \{ cmd = ""(WarpToUT|TimeJump)"", +args = \{ ut = ""([0-9.]+)""(?:, maxRate = ""([0-9]+)"")?"))
                    {
                        double to = double.Parse(m.Groups[2].Value, IC);
                        if (to >= arrival)
                            break;
                        if (m.Groups[1].Value == "WarpToUT")
                            for (double step = double.Parse(m.Groups[3].Value, IC) * 0.5; at + step < to; at += step)
                                Frame(at + step);
                        at = to;
                        for (int f = 0; f < 3; f++)
                            Frame(at + f * 0.02);
                    }
                    output.WriteLine((turn ? "turn on" : "turn off") + "\n  " + string.Join("\n  ", said));
                    bool clean = required.All(p => said.Any(l => Regex.IsMatch(l, p))) && !forbidden.Any(p => said.Any(l => Regex.IsMatch(l, p)));
                    Assert.Equal(turn, clean);
                }
            }
        }

        // A lane that watches a launch by the seam's answered `relaunchUt`: LH-2's launches move with the turn,
        // and its offsets still land on the recorded instants its header lists. LH-1 is held by
        // LoopHandOverLaneSpecTests.
        [Theory]
        [InlineData("LH-2-reaim-later-loop-launch-burns.toml", "dres-orbit-recorded", 0.0, true)]
        public void TheLaunchLanes_NameTheUnitsLaunches(string specName, string fixture, double anchor, bool turned)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(specName);
            Assert.Contains("fixtures/saves/" + fixture + "\"", spec);
            using (LoopWorld world = LoopWorld.StockAsTheGameReadsIt())
            {
                Loop loop = LoadLane(world, fixture, anchor, turn: true);
                Assert.NotNull(loop.Unit.PathClock);
                output.WriteLine("eligible=" + loop.Plan.MoonTurnEligible + " " + loop.Plan.DepartureTurnDecline);
                Assert.Equal(turned, loop.Plan.MoonTurnEligible);
                var launches = new List<double>();
                for (long w = 0; w < 3; w++)
                {
                    double launch = loop.Unit.LaunchUTForCycle(w);
                    launches.Add(launch);
                    // The launch time is the turn: the clock then runs from the pad to the edge with no wait.
                    double psi = loop.Unit.ReaimSchedule.Value.MoonLaunch?.Turns.For(w).TurnDegrees ?? 0.0;
                    double exit = loop.Plan.RecordedSoiExitUT;
                    double waits = LiveOf(loop, exit, launch + 1.0) - launch
                        - (GhostPlaybackLogic.CompressSpanUT(exit, loop.Unit.LoiterCuts) - loop.Unit.SpanStartUT);
                    output.WriteLine("w" + w + " psiD=" + psi.ToString("F3", IC) + " waits=" + waits.ToString("F3", IC)
                        + " launch=" + launch.ToString("F3", IC));
                    Assert.Equal(turned, psi != 0.0);
                    Assert.InRange(waits, -0.05, 0.05);
                }
                // The header's own list, to the millisecond (LH-1 lists the two launches it flies).
                foreach (double l in turned ? launches : launches.Take(2))
                    Assert.Contains(" " + l.ToString("F3", IC), spec);
                if (!turned)
                    return;
                foreach (var row in new[] { (1003.0, 1029.240), (1230.0, 1256.240), (10702.3, 8446976.370), (11720.0, 8447994.070) })
                {
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(loop.Unit, launches[1] + row.Item1, out double loopUT, out long window));
                    Assert.Equal(1, window);
                    Assert.Equal(row.Item2, loopUT, 2);
                    // The planet has turned under the early launch by the angle the leg is turned, so the
                    // ship stands over the same place on the ground: the header's altitudes and distances hold.
                }
            }
        }

        private static double LiveOf(Loop loop, double recordedUT, double after)
        {
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(loop.Unit, after, recordedUT, out double live));
            return live;
        }

        // The flights of 2026-12-22 read a folded transfer's end 57 (V11A), 3.35 (V8), 1.02 (V13A), 108 (V10)
        // and 39.9 (V12A) spheres from the planet. Those are the FIRST arc's numbers at the arrival, to the
        // digit: on the first frame past the bend the seed is the second arc while the orbit object still
        // holds the first. The second arc ends on the sphere. The census waits that frame out, and still
        // measures an orbit that stays wrong.
        [Theory]
        [InlineData("moho-orbit-recorded", 57.13)]
        [InlineData("eve-orbit-recorded", 3.348)]
        [InlineData("jool-orbit-recorded", 1.0218)]
        [InlineData("dres-orbit-recorded", 108.40)]
        [InlineData("eeloo-orbit-recorded", 39.93)]
        public void TheArrivalCensus_DoesNotReadTheFirstArcAsTheSeconds(string fixture, double flownRatio)
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                Loop loop = Load(stock, fixture, 0.0, turn: true);
                List<OrbitSegment> arcs = loop.Legs(0).Where(s => s.bodyName == "Sun").ToList();
                Assert.Equal(2, arcs.Count);
                double seam = loop.Plan.RecordedArrivalUT, d = loop.Departure(0), live = LiveOf(loop, seam, d + 1.0);
                CelestialBody target = stock[loop.Plan.TargetBody];
                double Ratio(OrbitSegment arc) => (new StockGeometry(n => stock[n]).Place(arc, seam, live)
                    - target.orbit.getRelativePositionAtUT(live)).magnitude / target.sphereOfInfluence;
                output.WriteLine(fixture + " first arc " + Ratio(arcs[0]).ToString("F4", IC) + " second " + Ratio(arcs[1]).ToString("F4", IC));
                Assert.InRange(Ratio(arcs[0]), flownRatio * 0.999, flownRatio * 1.001);
                Assert.True(Ratio(arcs[1]) <= SeamEndpointOracle.DefaultRatioTolerance);
                Assert.True(MapRenderProbe.IsRecordedSeamInstantUsable(MapRenderProbe.SeamSeedKindReaimed, arcs[1].endUT, seam));
                Assert.False(MapRenderProbe.IsRecordedSeamInstantUsable(MapRenderProbe.SeamSeedKindReaimed, arcs[0].endUT, seam));

                double shift = live - seam;
                int behind = 0;
                for (int i = 0; i < SeamCrossingTracker.LateBodyChangeFrames; i++)
                    Assert.True(MapRenderProbe.WaitsForSeedOrbit(arcs[0].epoch + shift, arcs[1], shift, ref behind));
                Assert.False(MapRenderProbe.WaitsForSeedOrbit(arcs[0].epoch + shift, arcs[1], shift, ref behind));
                Assert.False(MapRenderProbe.WaitsForSeedOrbit(arcs[1].epoch + shift, arcs[1], shift, ref behind));
                Assert.Equal(0, behind);
                Assert.False(MapRenderProbe.WaitsForSeedOrbit(arcs[1].epoch, arcs[1], shift, ref behind)); // before its first drive
                Assert.False(MapRenderProbe.WaitsForSeedOrbit(arcs[0].epoch + shift, null, shift, ref behind));
            }
        }

        // The bend itself, measured as a hand-over between two arcs of the Sun: flown through, jumped over, and
        // with a second arc that starts somewhere else.
        [Fact]
        public void TheBend_IsMeasuredWhereTheTwoArcsMeet()
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                Loop loop = Load(stock, "moho-orbit-recorded", 0.0, turn: true);
                List<OrbitSegment> arcs = loop.Legs(0).Where(s => s.bodyName == "Sun").ToList();
                double fold = arcs[1].startUT, bend = LiveOf(loop, fold, loop.Departure(0) + 1.0);
                List<SeamCrossingTracker.Join> Joins(double off, params double[] lives)
                {
                    var tracker = new SeamCrossingTracker(new StockGeometry(n => stock[n]));
                    var crossings = new List<SeamCrossingTracker.Crossing>();
                    var joins = new List<SeamCrossingTracker.Join>();
                    OrbitSegment last = arcs[0];
                    foreach (double live in lives)
                        for (int frame = 0; frame < 2; frame++) // the orbit follows its seed a frame late
                        {
                            OrbitSegment seed = loop.Drawn(live, out double loopUT, out _), conic = frame == 0 ? last : seed;
                            last = seed;
                            if (seed.startUT == fold && frame == 1)
                                conic.meanAnomalyAtEpoch += off;
                            conic.epoch += live - loopUT;
                            tracker.Observe(new SeamCrossingTracker.Sample
                            {
                                Pid = 7, RecId = loop.Transfer.RecordingId, Cycle = "u0", HeadUT = loopUT, Shift = live - loopUT,
                                Conic = conic, Seed = seed, OnConic = true, Reaimed = true, Segments = loop.Transfer.OrbitSegments,
                            }, crossings);
                            if (tracker.TryGetJoin(out SeamCrossingTracker.Join j))
                                joins.Add(j);
                        }
                    Assert.Empty(crossings);
                    return joins;
                }
                SeamCrossingTracker.Join flown = Assert.Single(Joins(0.0, bend - 20.0, bend - 1.0, bend + 1.0, bend + 20.0));
                output.WriteLine(SeamCrossingTracker.FormatJoin(flown));
                Assert.Equal(SeamCrossingTracker.VerdictClean, flown.Verdict);
                Assert.Equal(fold, flown.RecordedUT);
                Assert.Matches("^seam-join pid=7 recId=[\\w-]+ cycle=u0 body=Sun verdict=clean gap=[0-9]{1,3}m tol=1000m recordedUT=", SeamCrossingTracker.FormatJoin(flown));
                Assert.Equal(SeamCrossingTracker.VerdictClean, Assert.Single(Joins(0.0, bend - 500000.0, bend + 150000.0)).Verdict);
                Assert.Equal(SeamCrossingTracker.VerdictGap, Assert.Single(Joins(1e-3, bend - 1.0, bend + 1.0)).Verdict);
                Assert.Empty(Joins(0.0, bend - 20.0, bend - 1.0));
            }
        }

        // catches: a burn over the ground recorded in the last minute before the edge drawn after the wait,
        // where the planet has turned on under it: 1.3 to 1.85 spheres off the turned orbit, out and back.
        // Every place the ship is drawn at, from before the wait to the departure, against the recorded
        // path turned by psiD.
        [Theory]
        [InlineData(20.0, 19.0)]
        [InlineData(40.0, 39.0)]
        [InlineData(5.0, 4.0)]
        public void ABurnInTheLastMinute_IsFlownBeforeTheWait_OnTheTurnedPath(double endsBefore, double waitsBefore)
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                Reset();
                ParsekLog.SuppressLogging = true;
                OrbitSegment before = default(OrbitSegment), after = before;
                double starts = Math.Max(31.8, endsBefore + 10.0);
                var loop = new Loop
                {
                    Stock = n => stock[n],
                    Unit = DepartureTurnLaneSyncTests.Unit("duna-direct-recorded", 0.0, out Recording t, r =>
                    {
                        int sun = r.OrbitSegments.FindIndex(o => o.bodyName == "Sun");
                        if (sun < 2 || r.OrbitSegments[sun - 1].bodyName != "Kerbin")
                            return;
                        double exit = r.OrbitSegments[sun].startUT;
                        before = r.OrbitSegments[sun - 2];
                        after = r.OrbitSegments[sun - 1];
                        before.endUT = exit - starts;
                        after.startUT = exit - endsBefore;
                        after.inclination += 0.05;
                        r.OrbitSegments[sun - 2] = before;
                        r.OrbitSegments[sun - 1] = after;
                        int s = r.TrackSections.FindIndex(x => Math.Abs(x.endUT - exit) < 1.0);
                        TrackSection coast = r.TrackSections[s];
                        coast.startUT = exit - endsBefore;
                        coast.checkpoints = new List<OrbitSegment> { after };
                        r.TrackSections[s] = coast;
                        while (r.TrackSections[s - 1].referenceFrame != ReferenceFrame.OrbitalCheckpoint)
                            r.TrackSections.RemoveAt(--s);
                        TrackSection park = r.TrackSections[s - 1];
                        park.endUT = exit - starts;
                        r.TrackSections[s - 1] = park;
                        var frames = new List<TrajectoryPoint>();
                        for (double ut = exit - starts; ut <= exit - endsBefore; ut += 0.5)
                            frames.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin", altitude = 83559286.0 });
                        r.TrackSections.Insert(s, new TrackSection
                        {
                            startUT = exit - starts, endUT = exit - endsBefore, referenceFrame = ReferenceFrame.Absolute,
                            environment = SegmentEnvironment.ExoPropulsive, frames = frames,
                        });
                    }),
                    Transfer = t,
                };
                Assert.Equal("Kerbin", after.bodyName);
                double end = loop.Plan.RecordedSoiExitUT, day = loop.Unit.LaunchBodyRotationPeriodSeconds;
                Assert.True(loop.Plan.DepartureTurnEligible, loop.Plan.DepartureTurnDecline);
                Assert.Equal(end - waitsBefore, loop.Plan.DepartureTurnHoldUT, 6);
                var geometry = new StockGeometry(n => stock[n]);
                Vector3d Kerbin(double live) => stock["Kerbin"].orbit.getRelativePositionAtUT(live);
                // The recorded ship over the planet, turned about the pole (z in the orbit frame).
                Vector3d Recorded(double ut, double turn)
                {
                    Vector3d p = geometry.Place(ut < after.startUT ? before : after, ut, 0.0) - Kerbin(0.0);
                    double a = turn * Math.PI / 180.0, c = Math.Cos(a), s = Math.Sin(a);
                    return new Vector3d(p.x * c - p.y * s, p.x * s + p.y * c, p.z);
                }
                for (long w = 0; w < 2; w++)
                {
                    double d = loop.Departure(w), advance = loop.Advance(w), psi = loop.Unit.ArrivalTurnSource.LaunchTurnDegrees(w);
                    Assert.NotEqual(0.0, psi);
                    var window = new ReaimedTrajectory(loop.Transfer, loop.Legs(w), null, 0.0, null, null, double.NaN, end, psi);
                    int samples = 0, waiting = 0;
                    double worst = 0.0;
                    void Check(double live)
                    {
                        Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(loop.Unit, live, out double loopUT, out long cycle));
                        Assert.Equal(w, cycle);
                        bool overTheGround = ReferenceEquals(ReaimedTrajectory.DrawnSourceAt(window, loopUT), loop.Transfer);
                        Vector3d drawn = overTheGround
                            ? Recorded(loopUT, (live - loopUT) / day * 360.0) // the planet has turned that far since
                            : geometry.Place(loop.Drawn(live, out _, out _), loopUT, live) - Kerbin(live);
                        samples += overTheGround ? 1 : 0;
                        waiting += Math.Abs(loopUT - loop.Plan.DepartureTurnHoldUT) < 1e-3 ? 1 : 0;
                        worst = Math.Max(worst, (drawn - Recorded(loopUT, psi)).magnitude / stock["Kerbin"].sphereOfInfluence);
                    }
                    for (double live = d - advance - starts - 40.0; live < d - advance; live += 0.5)
                        Check(live);
                    for (double live = d - advance; live < d - 60.0; live += 60.0)
                        Check(live);
                    for (double live = d - 60.0; live < d; live += 0.5)
                        Check(live);
                    output.WriteLine("w" + w + " psiD=" + psi.ToString("F2", IC) + " advance=" + advance.ToString("F0", IC)
                        + " drawn over the ground=" + samples + " waiting=" + waiting + " worst=" + worst.ToString("F5", IC) + " spheres");
                    Assert.InRange(samples, 2.0 * (starts - endsBefore) - 3.0, 2.0 * (starts - endsBefore) + 3.0);
                    Assert.True(waiting > 100);
                    Assert.InRange(worst, 0.0, 0.002);
                    SeamCrossingTracker.Crossing c0 = Assert.Single(loop.Fly(d - endsBefore + 0.5, d + 45.0, 0.5, out _));
                    Assert.Equal(SeamCrossingTracker.VerdictClean, c0.Verdict);
                }
            }
        }

        // catches: a wait so close to the end of the planet's leg that the map blanks the ship between two
        // refreshes of its live window, and a wait put on another axis than the clock's.
        [Fact]
        public void TheWaitStandsOutsideOneMapRefresh_OnTheCompressedClock()
        {
            Assert.True(OrbitDepartureTurn.LaunchHoldLeadSeconds > ParsekPlaybackPolicy.MapOrbitReseedMaxGameSecondsPerTick);
            Assert.Equal(4930.0, GhostPlaybackLogic.LaunchHoldPhasePos(5930.0, null, 1000.0));
            Assert.Equal(4430.0, GhostPlaybackLogic.LaunchHoldPhasePos(5930.0,
                new[] { new GhostPlaybackLogic.LoopCut { StartUT = 2000.0, LengthSeconds = 500.0 } }, 1000.0));
            Assert.True(double.IsNaN(GhostPlaybackLogic.LaunchHoldPhasePos(double.NaN, null, 1000.0)));
        }

        // Every other committed unit that launches early: its departure may not turn (V8 and V32T's Eve flight goes
        // by the Mun, a Duna flight with a parking orbit round the Sun that is not aimed from its burn), so a jump is left at the
        // departure. The wait before it is with the planet all the same.
        // catches: a ship that leaves its planet when the wait starts, to stand where the planet's centre will
        // be at the departure and be driven over by it, and a second jump.
        [Theory]
        [InlineData("eve-orbit-recorded", 0.0, "launch-moon")]
        [InlineData("eve-gilly-recorded", 0.0, "launch-moon")]
        [InlineData("duna-park-recorded", 5336112610.6518345, "solar-park")]
        public void AShipThatMayNotTurn_WaitsWithThePlanet_AndJumpsOnceAtTheDeparture(string fixture, double anchor, string reason)
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                const double lead = OrbitDepartureTurn.LaunchHoldLeadSeconds;
                var before = new List<double>(); // the largest distance from the planet during each wait
                foreach (bool on in new[] { false, true })
                {
                    KeptFirstLeg.OffForTesting = reason == "solar-park"; // the shape such a flight has when its burn round the Sun is refused
                    Loop loop = Load(stock, fixture, anchor, on);
                    KeptFirstLeg.OffForTesting = false;
                    Assert.Equal(reason, loop.Plan.DepartureTurnDecline);
                    Assert.True(loop.Unit.LaunchHoldEngaged);
                    Assert.Null(loop.Unit.ArrivalTurnSource);
                    Assert.Equal(loop.Plan.RecordedSoiExitUT - (on ? lead : 0.0), loop.Unit.RecordedSoiExitUT, 6);
                    for (int w = 0; w < 8; w++)
                    {
                        double advance = loop.Advance(w);
                        Assert.InRange(advance, 100.0, 21600.0);
                        double exit = loop.Unit.PhaseAnchorUT + w * loop.Unit.CadenceSeconds - loop.Unit.SpanStartUT
                            + GhostPlaybackLogic.CompressSpanUT(loop.Plan.RecordedSoiExitUT, loop.Unit.LoiterCuts);
                        double starts = exit - advance - (on ? lead : 0.0);
                        double[] waits = { starts + 1.0, exit - 0.5 * advance, exit - lead - 1.0, exit - 1.0 };
                        double far = waits.Max(at => Math.Abs(loop.PlanetDistance(at) - 1.0));
                        SeamCrossingTracker.Crossing c = Assert.Single(loop.Fly(starts - 100.0, exit + 100.0, 20.0, out string census));
                        output.WriteLine(fixture + " on=" + on + " w" + w + " wait=" + advance.ToString("F0", IC) + " planet distance "
                            + string.Join(" ", waits.Select(at => loop.PlanetDistance(at).ToString("F4", IC))) + " | "
                            + SeamCrossingTracker.FormatCrossing(c) + " | " + census);
                        Assert.Equal(SeamCrossingTracker.VerdictJump, c.Verdict);
                        if (!on)
                        {
                            before.Add(far);
                            Assert.All(waits, at => Assert.Equal("Sun", loop.Drawn(at, out _, out _).bodyName));
                            continue;
                        }
                        Assert.All(waits, at => Assert.Equal("Kerbin", loop.Drawn(at, out _, out _).bodyName));
                        Assert.InRange(far, 0.0, 0.001);
                        Assert.True(before[w] > 0.01, "w" + w + " the control stands with the planet too: " + before[w].ToString("F4", IC));
                        Assert.Empty(loop.Fly(starts - 100.0, exit - 0.5, 20.0, out _));
                        Assert.Equal("Sun", loop.Drawn(exit + 0.5, out double loopUT, out long window).bodyName);
                        Assert.Equal(w, window);
                        Assert.Equal(loop.Plan.RecordedSoiExitUT + 0.5, loopUT, 2);
                    }
                }
                // The jump the flight cannot be rid of is never the wait's doing: standing off by three spheres
                // of influence is what the old wait added.
                Assert.True(before.Max() > 0.3);
            }
        }
    }
}
