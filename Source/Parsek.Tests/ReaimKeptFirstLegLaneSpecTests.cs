using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Display;
using Parsek.MapRender;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The pre-flight model of lanes V20M, V20T and V20K (step 3 of docs/dev/plans/plan-reaim-two-arc-trips.md)
    /// and V3S (step 4): every stop is recomputed from the unit the real builder makes of kerbin-return-recorded,
    /// or of duna3-landing-stock, for a loop switched on now, the real resolver's orbits are flown past the real crossing census at those stops, and
    /// every log pattern is run over the lines the code writes.
    /// </summary>
    [Collection("Sequential")]
    public partial class ReaimKeptFirstLegLaneSpecTests : IDisposable
    {
        private const string Fixture = "kerbin-return-recorded";
        private const string Tree = "6c0002fea2134f688e2c3e9252026543";
        // The save's clock and the few seconds the lane's first steps take.
        private const double SwitchOnUT = 60393900.0;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        // Written by the seam, the far watch, the scene load and the map's own summaries.
        private static readonly string[] FlightOnly =
        {
            "missionconfig applied:", "SetLoopEnabled:", "startloopplayback initiated:", "FastForwardToEventUT:",
            "\\[FarWatch\\]", "ShouldPopulateTerminalOrbit", "faithful-parity summary", "seam-endpoint summary",
            "loadgame ", "ParsekTrackingStation initialized", "Split summary:", "phase=GhostCreated", "factory chain ",
            "ParsekKSC initialized", "\\[KSCGhost\\]", "launchfromeditor ", "\\[CameraFollow\\]",
        };

        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public ReaimKeptFirstLegLaneSpecTests(ITestOutputHelper output)
        {
            this.output = output;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        internal sealed class StockGeometry : SeamCrossingTracker.IGeometry
        {
            private readonly Func<string, CelestialBody> stock;
            internal StockGeometry(Func<string, CelestialBody> stock) { this.stock = stock; }

            internal Vector3d Place(OrbitSegment s, double ut, double liveUT)
            {
                CelestialBody body = stock(s.bodyName);
                Vector3d at = new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                    s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body).getRelativePositionAtUT(ut);
                for (; body.bodyName != "Sun"; body = body.orbit.referenceBody)
                    at += body.orbit.getRelativePositionAtUT(liveUT);
                return at;
            }

            public bool TryGapMeters(OrbitSegment a, double aUT, OrbitSegment b, double bUT, double liveUT, out double m)
            {
                m = (Place(a, aUT, liveUT) - Place(b, bUT, liveUT)).magnitude;
                return true;
            }
            public double SoiRadius(string b) => b == "Sun" ? double.PositiveInfinity : stock(b).sphereOfInfluence;
            public double PhaseLockAllowance(string b, double shift) => 0.0;
            public bool TryNextRecording(string rec, out string next, out IReadOnlyList<OrbitSegment> legs)
            {
                next = null;
                legs = null;
                return false;
            }
        }

        private static List<OrbitSegment> Window(GhostPlaybackLogic.LoopUnit unit, Recording rec, long w)
        {
            Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments), rec.OrbitSegments,
                unit.ReaimPlan.Value, unit.ReaimSchedule.Value, w, out List<OrbitSegment> segs, out _));
            return segs;
        }

        // The ghost on the map at each instant, as the probe hands it to the census.
        private void Fly(GhostPlaybackLogic.LoopUnit unit, Recording rec, Func<string, CelestialBody> stock,
            IEnumerable<(double At, string Body, long Cycle)> stops)
        {
            var census = new SeamCrossingTracker(new StockGeometry(stock));
            var found = new List<SeamCrossingTracker.Crossing>();
            foreach ((double at, string body, long wantCycle) in stops)
            {
                double live = unit.PhaseAnchorUT + at;
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double head, out long cycle));
                Assert.Equal(wantCycle, cycle);
                List<OrbitSegment> segs = Window(unit, rec, cycle);
                OrbitSegment leg = segs[MapRenderProbe.FindCoveringOrbitSegmentIndex(segs, head)];
                Assert.True(leg.bodyName == body, at.ToString("R", IC) + " is at " + leg.bodyName + ", not " + body);
                OrbitSegment drawn = leg;
                double shift = live - head - GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(unit, live, head, rec);
                drawn.epoch += shift;
                found.Clear();
                census.Observe(SeamCrossingTracker.OnStandingClock(new SeamCrossingTracker.Sample
                {
                    Pid = 100000, RecId = rec.RecordingId, Cycle = "u" + cycle.ToString(IC), HeadUT = live - shift, Shift = shift,
                    Conic = drawn, Seed = leg, OnConic = true, Reaimed = true, Segments = rec.OrbitSegments,
                }, unit, live), found);
                lines.AddRange(found.Select(c => "[Parsek][VERBOSE][MapRender] " + SeamCrossingTracker.FormatCrossing(c)));
                if (census.TryGetJoin(out SeamCrossingTracker.Join join))
                    lines.Add("[Parsek][VERBOSE][MapRender] " + SeamCrossingTracker.FormatJoin(join));
            }
            lines.Add("[Parsek][VERBOSE][MapRender] " + census.FormatCensus());
        }

        private static List<double> Stops(string spec, string cmd)
            => Regex.Matches(spec, "(?m)^  \\{ cmd = \"" + cmd + "\", +args = \\{ ut = \"\\$\\{mc\\.phaseAnchorUt\\+(\\d+)\\}\"")
                .Cast<Match>().Select(m => double.Parse(m.Groups[1].Value, IC)).ToList();

        private void Check(string spec, int required, params string[] bad)
        {
            List<string> want = DepartureTurnLaneSyncTests.Patterns(spec, "required"),
                forbidden = DepartureTurnLaneSyncTests.Patterns(spec, "forbidden");
            Assert.Equal(required, want.Count(p => !FlightOnly.Any(p.StartsWith)));
            foreach (string p in want.Where(p => !FlightOnly.Any(p.StartsWith)))
                Assert.True(lines.Any(l => Regex.IsMatch(l, p)), "no line for " + p + "\n" + string.Join("\n", lines.Where(l => l.Contains("seam-") || l.Contains("kept"))));
            foreach (string p in forbidden)
                Assert.False(lines.Any(l => Regex.IsMatch(l, p)), "a good run writes " + p);
            foreach (string b in bad)
                Assert.True(forbidden.Any(p => Regex.IsMatch(b, p)), "nothing forbids " + b);
        }

        [Fact]
        public void V20M_StopsAtEveryEdgeOfTwoLaunches_AndItsPatternsReadTheCodesOwnLines()
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec("V20M-jool-kerbin-player-loop.toml");
            using (var stock = new StockReaimBodies())
            {
                GhostPlaybackLogic.LoopUnit unit = DepartureTurnLaneSyncTests.Unit(Fixture, SwitchOnUT, out Recording rec);
                Assert.True(unit.PhaseAnchorUT > SwitchOnUT);
                ReaimMissionPlan plan = unit.ReaimPlan.Value;
                var want = new List<(double Jump, double Until, string Body, long Cycle)>();
                for (long w = 0; w <= 1; w++)
                {
                    double launch = unit.LaunchUTForCycle(w) - unit.PhaseAnchorUT;
                    double Off(double recordedUT) => Math.Round(launch + GhostPlaybackLogic.CompressSpanUT(recordedUT, unit.LoiterCuts) - unit.SpanStartUT);
                    void Stop(double ut, double by, string body, double dwell = 12.0) => want.Add((Off(ut) + by, Off(ut) + by + dwell, body, w));
                    List<OrbitSegment> legs = Window(unit, rec, w).Where(s => s.bodyName == "Sun").ToList();
                    double bend = legs.Where(s => s.startUT > plan.RecordedDepartureUT).Select(s => s.startUT).DefaultIfEmpty(double.NaN).Single();
                    Stop(plan.RecordedSoiExitUT, -60.0, "Jool");
                    Stop(plan.RecordedSoiExitUT, 180.0, "Sun");
                    Stop(plan.RecordedDepartureUT, -120.0, "Sun");
                    if (w == 0)
                        Stop(plan.RecordedDepartureUT, -30.0, "Sun", 60.0); // the far watch
                    Stop(plan.RecordedDepartureUT, 120.0, "Sun");
                    if (!double.IsNaN(bend)) // the aimed arc is two arcs on some launches
                    {
                        Stop(bend, -90.0, "Sun");
                        Stop(bend, 150.0, "Sun");
                    }
                    Stop(plan.RecordedArrivalUT, -60.0, "Sun");
                    Stop(plan.RecordedArrivalUT, 180.0, "Kerbin");
                }
                output.WriteLine("anchor " + unit.PhaseAnchorUT.ToString("R", IC) + " cadence " + unit.CadenceSeconds.ToString("R", IC) + " stops "
                    + string.Join(" ", want.Select(s => s.Jump.ToString("F0", IC))));
                foreach (string l in lines.Where(l => l.Contains("kept first leg") || l.Contains("transfer plane"))) output.WriteLine(l);
                Fly(unit, rec, n => stock[n], want.SelectMany(s => new[] { (s.Jump, s.Body, s.Cycle), (s.Until, s.Body, s.Cycle) }));
                foreach (string l in lines.Where(l => l.Contains("seam-"))) output.WriteLine(l);
                Assert.Equal(want.Select(s => s.Jump), Stops(spec, "TimeJump"));
                Assert.Equal(want.Select(s => s.Until), Stops(spec, "WarpToUT"));
                Assert.Contains("saveTemplate       = \"fixtures/saves/" + Fixture + "\"", spec);
                Assert.Contains("{ cmd = \"FarWatch\", args = { op = \"start\", tree = \"" + Tree + "\", mode = \"follow\" }", spec);
                // The ship's attitude at the first and the last second of the far watch.
                IPlaybackTrajectory flown = ReaimPlaybackResolver.Shared.ResolveForFrame(unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments),
                    rec, plan, unit.ReaimSchedule.Value, 0, out _);
                var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true);
                GhostCoastAttitudePlan attitude = GhostCoastAttitudePlan.Build(flown, UnityEngine.Vector3.up, b => stock[b].Radius, b => bodies.RotationPeriod(b));
                foreach (double at in new[] { plan.RecordedDepartureUT - 30.0, plan.RecordedDepartureUT + 30.0 })
                    lines.Add("[Parsek][INFO][GhostAttitude] " + GhostAttitudeSeams.FormatCoastLine(rec.RecordingId,
                        attitude.Resolve(at, flown.OrbitSegments.First(s => at < s.endUT))));
                foreach (string l in lines.Where(l => l.Contains("Coast attitude"))) output.WriteLine(l);
                List<string> pinned = DepartureTurnLaneSyncTests.Patterns(spec, "required");
                string nose = lines.First(l => l.Contains("source=as-recorded"));
                Assert.Contains(pinned, p => Regex.IsMatch(nose, p));
                Assert.DoesNotContain(pinned, p => Regex.IsMatch(nose.Replace("engines-ahead", "engines-behind"), p));
                Check(spec, 14,
                    "kept first leg: member=x window=1 verdict=refused reason=burn-turn psi=1.000",
                    "kept first leg: mission='x' member=y loop=refused reason=launch-moon exitUT=1",
                    "seam-crossing pid=1 recId=0a cycle=u1 from=Jool to=Sun verdict=jump ratio=1.0",
                    "seam-crossing pid=1 recId=0a cycle=u0 from=Sun to=Kerbin verdict=unmeasured ratio=",
                    "seam-join pid=1 recId=0a cycle=u0 body=Sun verdict=gap gap=5000m",
                    "drone follow target jumped kind=SameBody");
            }
        }

        [Fact]
        public void V20T_FliesOverKerbinsEdgeInTheTrackingStation()
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec("V20T-jool-kerbin-ts-arrival.toml");
            using (var stock = new StockReaimBodies())
            {
                GhostPlaybackLogic.LoopUnit unit = DepartureTurnLaneSyncTests.Unit(Fixture, SwitchOnUT, out Recording rec);
                double entry = Math.Round(unit.LaunchUTForCycle(0) - unit.PhaseAnchorUT
                    + GhostPlaybackLogic.CompressSpanUT(unit.ReaimPlan.Value.RecordedArrivalUT, unit.LoiterCuts) - unit.SpanStartUT);
                output.WriteLine("Kerbin's edge " + entry.ToString("F0", IC));
                Fly(unit, rec, n => stock[n], new[] { (entry - 60.0, "Sun", 0L), (entry + 180.0, "Kerbin", 0L) });
                Assert.Equal(new[] { entry - 60.0 }, Stops(spec, "TimeJump"));
                Assert.Equal(new[] { entry + 180.0 }, Stops(spec, "WarpToUT"));
                lines.Add("[Parsek][INFO][GhostMap] " + GhostMapPresence.FormatVesselIdRefill(1));
                Check(spec, 5,
                    "kept first leg: member=x window=0 verdict=refused reason=burn-turn psi=1.000",
                    "seam-crossing pid=1 recId=0a cycle=u0 from=Sun to=Kerbin verdict=jump ratio=1.0",
                    "seam-crossing pid=1 recId=0a cycle=u0 from=Sun to=Kerbin verdict=unmeasured ratio=");
            }
        }

        // A landing: the same two launches, and beside the ship through the burn round the Sun, the capture burn
        // with the parking orbit cut after it, and the way down. Its way in passes Ike and is turned: the edges of
        // Duna and Ike join too. The moon's place needs the bodies' orbits, so these are the game's own.
        [Fact]
        public void V3S_StopsAtTheEdges_TheBurns_AndTheLanding_AndItsPatternsReadTheCodesOwnLines()
        {
            const string landing = "duna3-landing-stock", landingTree = "3b58b100326e4084bae00c66f682a19e";
            const double switchOnUT = 149661300.0; // the save's clock and the lane's first steps
            string spec = DepartureTurnLaneSyncTests.ReadSpec("V3S-duna-sun-burn-landing-loop.toml");
            using (LoopRules.LoopWorld stock = LoopRules.LoopWorld.StockAsTheGameReadsIt())
            {
                GhostPlaybackLogic.LoopUnit unit = DepartureTurnLaneSyncTests.Unit(landing, switchOnUT, out Recording rec, bodies: stock.Bodies);
                Assert.True(unit.PhaseAnchorUT > switchOnUT + 1000.0);
                ReaimMissionPlan plan = unit.ReaimPlan.Value;
                GhostPlaybackLogic.LoopCut cut = Assert.Single(unit.LoiterCuts);
                var jumps = new List<double>(); var untils = new List<double>();
                var onMap = new List<(double At, string Body, long Cycle)>();
                double Off(long w, double recordedUT)
                {
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, unit.LaunchUTForCycle(w) + 1.0, recordedUT, out double live));
                    return Math.Round(live - unit.PhaseAnchorUT);
                }
                void Stop(long w, double recordedUT, double by, double until, string body)
                {
                    double at = Off(w, recordedUT);
                    jumps.Add(at + by); untils.Add(at + until);
                    if (body == null) return; // beside the ship, off the map
                    onMap.Add((at + by, body, w)); onMap.Add((at + until, body, w));
                }
                for (long w = 0; w <= 1; w++)
                {
                    Stop(w, plan.RecordedSoiExitUT, -60.0, -48.0, "Kerbin");
                    Stop(w, plan.RecordedSoiExitUT, 180.0, 192.0, "Sun");
                    Stop(w, plan.RecordedDepartureUT, -120.0, -108.0, "Sun");
                    if (w == 0) Stop(w, plan.RecordedDepartureUT, -90.0, 30.0, null); // the engine burns from -71 to -19
                    Stop(w, plan.RecordedDepartureUT, 120.0, 132.0, "Sun");
                    // The ship gets to the edge as late as the turn needs, so the edge is read a moment inside it.
                    Stop(w, plan.RecordedArrivalUT + 1.0, -61.0, -49.0, "Sun");
                    Stop(w, plan.RecordedArrivalUT + 1.0, 179.0, 191.0, "Duna");
                    OrbitSegment[] ike = rec.OrbitSegments.Where(o => o.bodyName == "Ike").ToArray();
                    Stop(w, ike[0].startUT, -60.0, -48.0, "Duna");
                    Stop(w, ike[0].startUT, 180.0, 192.0, "Ike");
                    Stop(w, ike[ike.Length - 1].endUT, -60.0, -48.0, "Ike");
                    Stop(w, ike[ike.Length - 1].endUT, 180.0, 192.0, "Duna");
                    if (w != 0) continue;
                    Stop(w, cut.StartUT - 0.5, -90.0, 30.0, null); // the capture burn and the cut at its end
                    Stop(w, 66368868.3, -60.0, 330.0, null); // the watch starts, the air, the parachutes, the touchdown at 66369159.8
                }
                output.WriteLine("anchor " + unit.PhaseAnchorUT.ToString("R", IC) + "\n" + string.Join("\n", jumps.Zip(untils, (a, b) => a.ToString("F0", IC) + " " + b.ToString("F0", IC))));
                foreach (string l in lines.Where(l => l.Contains("kept first leg") || l.Contains("MissionLoopUnit") || l.Contains("departure turn"))) output.WriteLine(l);
                Fly(unit, rec, n => stock[n], onMap);
                foreach (string l in lines.Where(l => l.Contains("seam-"))) output.WriteLine(l);
                IPlaybackTrajectory flown = ReaimPlaybackResolver.Shared.ResolveForFrame(unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments),
                    rec, plan, unit.ReaimSchedule.Value, 0, out _);
                var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true);
                GhostCoastAttitudePlan attitude = GhostCoastAttitudePlan.Build(flown, UnityEngine.Vector3.up, b => stock[b].Radius, b => bodies.RotationPeriod(b));
                foreach (double at in new[] { plan.RecordedDepartureUT - 50.0, plan.RecordedDepartureUT + 30.0 })
                    lines.Add("[Parsek][INFO][GhostAttitude] " + GhostAttitudeSeams.FormatCoastLine(rec.RecordingId,
                        attitude.Resolve(at, flown.OrbitSegments.First(s => at < s.endUT))));
                double shift = GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(unit, cut.StartUT - 10.0, 0, unit.TransferMemberIndex);
                lines.Add("[Parsek][VERBOSE][Engine] target side before a cut parking orbit: #6 rec=" + rec.RecordingId + " cycle=0 bodyFixedShift="
                    + shift.ToString("F1", IC) + "s keeps the recorded samples on their orbit, loopUT=50770859.7");
                foreach (string l in lines.Where(l => l.Contains("Coast attitude") || l.Contains("target side"))) output.WriteLine(l);
                Assert.Equal(jumps, Stops(spec, "TimeJump"));
                Assert.Equal(untils, Stops(spec, "WarpToUT"));
                Assert.Contains("saveTemplate       = \"fixtures/saves/" + landing + "\"", spec);
                Assert.Equal(3, Regex.Matches(spec, Regex.Escape("{ cmd = \"FarWatch\", args = { op = \"start\", tree = \"" + landingTree + "\", mode = \"follow\" }")).Count);
                string nose = lines.First(l => l.Contains("source=as-recorded"));
                List<string> pinned = DepartureTurnLaneSyncTests.Patterns(spec, "required");
                Assert.Contains(pinned, p => Regex.IsMatch(nose, p));
                Check(spec, 21,
                    "kept first leg: member=x window=1 verdict=refused reason=burn-turn psi=1.000",
                    "kept first leg: mission='x' member=y loop=refused reason=launch-moon exitUT=1",
                    "seam-crossing pid=1 recId=0a cycle=u1 from=Kerbin to=Sun verdict=jump ratio=1.0",
                    "landing turn not eligible reason=moon-pass",
                    "seam-crossing pid=1 recId=0a cycle=u0 from=Sun to=Duna verdict=jump ratio=1.000 ",
                    "seam-crossing pid=1 recId=0a cycle=u0 from=Duna to=Ike verdict=jump ratio=1.250 ",
                    "seam-crossing pid=1 recId=0a cycle=u0 from=Ike to=Duna verdict=unmeasured ratio=",
                    "seam-crossing pid=1 recId=0a cycle=u0 from=Sun to=Duna verdict=unmeasured ratio=",
                    "seam-join pid=1 recId=0a cycle=u0 body=Sun verdict=gap gap=5000m",
                    "drone follow target jumped kind=SameBody");
            }
        }

        // A loop from before 1.0.7 that finishes its run: the ship waits beside Duna on an approach aimed under Duna's
        // ground, with nothing recorded there before it. The Director held the Sun's orbit over that wait and the re-aim skip then hid ship and line (run
        // 2026-12-23_1551); now the approach itself is the orbit both draw.
        [Fact]
        public void V3S_TheWaitBesideDuna_HasItsOrbitOnTheMap()
        {
            using (LoopRules.LoopWorld stock = LoopRules.LoopWorld.StockAsTheGameReadsIt())
            {
                GhostPlaybackLogic.LoopUnit unit = DepartureTurnLaneSyncTests.Unit(
                    "duna3-landing-stock", 149661300.0, out Recording rec, bodies: stock.Bodies, rules107FromUT: 1e10).EarlierRun.Unit;
                int frame = 500;
                MapRenderTrace.FrameCounterOverrideForTesting = () => frame;
                MapRenderTrace.ForceEnabledForTesting = true;
                try
                {
                    GhostMapPresence.ResetForTesting();
                    ShadowRenderDriver.Reset();
                    var scene = new ReaimLaunchPieceTests.OneGhostScene
                    {
                        Ghost = rec,
                        Index = unit.TransferMemberIndex,
                        Units = new GhostPlaybackLogic.LoopUnitSet(
                            new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { unit.OwnerIndex, unit } },
                            unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex)),
                        BodySurface = (string name, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo info) =>
                        {
                            info = default;
                            if (stock[name] == null) return false;
                            info.radius = stock[name].Radius;
                            info.gravParameter = stock[name].gravParameter;
                            return true;
                        },
                    };
                    int waiting = 0;
                    for (double at = unit.ArrivalHoldAtUT - unit.SpanStartUT - 200.0; at < unit.ArrivalHoldAtUT - unit.SpanStartUT + 400.0; at += 20.0)
                    {
                        frame++;
                        scene.UT = unit.PhaseAnchorUT + at;
                        Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, scene.UT, out double head, out _));
                        ShadowRenderDriver.RunFrame(scene);
                        Assert.True(ShadowRenderDriver.TryGetFreshStockConicSeed(77u, frame, out OrbitSegment drawn, out string body), "at " + at);
                        Assert.Equal(head < unit.ArrivalHoldAtUT - 1.0 ? "Sun" : "Duna", body);
                        if (body != "Duna") continue;
                        waiting++;
                        Assert.True(drawn.semiMajorAxis * (1.0 - drawn.eccentricity) < stock["Duna"].Radius);
                    }
                    Assert.True(waiting > 10, "waiting " + waiting);
                }
                finally
                {
                    GhostMapPresence.ResetForTesting();
                    ShadowRenderDriver.Reset();
                    MapRenderTrace.FrameCounterOverrideForTesting = null;
                    MapRenderTrace.ForceEnabledForTesting = false;
                }
            }
        }

        // The Space Center draws nothing of a flight that starts at Jool; the lane still stands where the ship is
        // round Kerbin, 70 percent of the way through its coast there.
        [Fact]
        public void V20K_StandsOnTheKerbinCoast()
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec("V20K-jool-kerbin-ksc-arrival.toml");
            using (new StockReaimBodies())
            {
                GhostPlaybackLogic.LoopUnit unit = DepartureTurnLaneSyncTests.Unit(Fixture, SwitchOnUT, out Recording rec);
                OrbitSegment coast = Window(unit, rec, 0).Where(s => s.bodyName == "Kerbin").OrderByDescending(s => s.endUT - s.startUT).First();
                double at = Math.Round(GhostPlaybackLogic.CompressSpanUT(coast.startUT + 0.7 * (coast.endUT - coast.startUT), unit.LoiterCuts) - unit.SpanStartUT);
                output.WriteLine("coast " + at.ToString("F0", IC));
                Assert.Equal(new[] { at }, Stops(spec, "TimeJump"));
                Assert.Equal(new[] { at + 12.0 }, Stops(spec, "WarpToUT"));
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, unit.PhaseAnchorUT + at, out double head, out long cycle));
                Assert.Equal(0L, cycle);
                Assert.InRange(head, coast.startUT, coast.endUT);
                Check(spec, 1);
            }
        }
    }
}
