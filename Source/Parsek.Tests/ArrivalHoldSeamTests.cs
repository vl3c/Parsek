using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
    /// Where a looped ship waits for its landing site, its station or its moons to come round: on the
    /// first instant of the target planet's leg, so it rides with the planet for the whole wait and flies
    /// on from the same place. The real unit clock over every committed re-aimed unit that waits, windows
    /// 0 to 20, with stock orbits for positions (map and flight both draw the leg that holds the clock's
    /// time, around its body where that body is now), and the crossing census the lanes read.
    /// </summary>
    [Collection("Sequential")]
    public class ArrivalHoldSeamTests : IDisposable
    {
        private const string Eve3 = "eve3-landing-stock";
        private const string DunaLanding = "duna-direct-landing-recorded";
        private const double Eve3Anchor = 149661400.0;

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;

        public ArrivalHoldSeamTests(ITestOutputHelper output)
        {
            this.output = output;
            Reset();
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            OrbitDepartureTurn.SwitchOffForTesting = false;
            ReaimPlaybackResolver.FoldPolicyForTesting = null;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            OptimizerRepeatPassSweepTests.Reset();
        }

        private sealed class Geometry : SeamCrossingTracker.IGeometry
        {
            private readonly Func<string, CelestialBody> stock;
            internal Geometry(Func<string, CelestialBody> stock) { this.stock = stock; }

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

        private sealed class Wait
        {
            internal string Name;
            internal GhostPlaybackLogic.LoopUnit Unit;
            internal Recording Transfer;
            internal Func<string, CelestialBody> Stock;
            // Instead of the clock's own time during the wait: the control, a ship that stands short of the leg.
            internal double? HeldAt;

            internal ReaimMissionPlan Plan => Unit.ReaimPlan.Value;
            internal double Arrival => Unit.ArrivalHoldAtUT;
            internal CelestialBody Planet => Stock(Plan.TargetBody);

            // Live time of the SOI entry of window w: the sphere exit and everything after it, up to here, are on the baseline.
            internal double Entry(long w) => (Unit.MoonLaunch != null ? Unit.LaunchUTForCycle(w) : Unit.PhaseAnchorUT + w * Unit.CadenceSeconds)
                + GhostPlaybackLogic.CompressSpanUT(Arrival, Unit.LoiterCuts) - Unit.SpanStartUT;

            // The wait itself, from the unit's own numbers.
            internal double Seconds(long w)
            {
                GhostPlaybackLogic.ResolveSpanLoopHoldsAndSlack(Unit.SpanEndUT - Unit.SpanStartUT, Unit.CadenceSeconds, w,
                    Unit.PhaseAnchorUT, Unit.SpanStartUT, Unit.LoiterCuts, Unit.ArrivalHoldSeconds, Unit.ArrivalHoldAtUT,
                    Unit.ArrivalAlignPeriodSeconds, Unit.ArrivalJointSecondaryPeriodSeconds, Unit.ArrivalJointSecondaryToleranceSeconds,
                    Unit.ArrivalJointMaxWholeHoldPeriods, out _, out double hold, Unit.ArrivalTurnSource, Unit.MoonLaunch);
                return hold;
            }

            internal bool ArrivesLater(long w) => Unit.ArrivalTurnSource != null && Unit.ArrivalTurnSource.ArrivesLaterSeconds(w) > 0.0;

            // Where the clock stands through the wait: at the edge, or short of it while the ship flies there.
            internal double Stand(long w) => ArrivesLater(w) ? Arrival - GhostPlaybackLogic.AimedArrivalStandSeconds : Arrival;

            internal double Clock(double live, out long window)
            {
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(Unit, live, out double loopUT, out window));
                return HeldAt.HasValue && loopUT == Stand(window) ? HeldAt.Value : loopUT;
            }

            // How far past the clock's time the ship's orbit is read.
            internal double Lead(double live, double loopUT)
                => HeldAt.HasValue ? 0.0 : GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(Unit, live, loopUT, Transfer);

            internal List<OrbitSegment> Legs(long window)
                => ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                    Unit.ResolveReaimMemberKey(Transfer.RecordingId, Transfer.OrbitSegments), Transfer.OrbitSegments,
                    Plan, Unit.ReaimSchedule.Value, window, out List<OrbitSegment> segs, out _) ? segs : Transfer.OrbitSegments;

            internal bool TryDrawn(double live, out OrbitSegment leg, out double loopUT, out long window)
            {
                loopUT = Clock(live, out window);
                List<OrbitSegment> legs = Legs(window);
                int i = TrajectoryMath.FindOrbitSegmentIndex(legs, loopUT);
                leg = i >= 0 ? legs[i] : default(OrbitSegment);
                return i >= 0;
            }

            // The drawn ship from the planet, in spheres of influence.
            internal Vector3d FromPlanet(double live, out string body)
            {
                Assert.True(TryDrawn(live, out OrbitSegment leg, out double loopUT, out _), Name + ": nothing drawn at " + live.ToString("R", IC));
                body = leg.bodyName;
                return (new Geometry(Stock).Place(leg, loopUT + Lead(live, loopUT), live) - Planet.orbit.getRelativePositionAtUT(live)) / Planet.sphereOfInfluence;
            }

            // Frames at the given live times through the census, the orbit following its seed a frame late as in the game.
            // The game registers a ghost's loop shift each half second, not each frame: refreshFrames holds it that long.
            internal List<string> Fly(IEnumerable<double> lives, long only = 0, int refreshFrames = 1)
            {
                double shift = double.NaN;
                int frame = 0;
                var tracker = new SeamCrossingTracker(new Geometry(Stock));
                var said = new List<string>();
                OrbitSegment? last = null;
                foreach (double live in lives)
                {
                    if (!TryDrawn(live, out OrbitSegment seed, out double loopUT, out long window) || window != only)
                        continue;
                    OrbitSegment conic = last ?? seed;
                    last = seed;
                    if (frame++ % refreshFrames == 0)
                        shift = live - loopUT - Lead(live, loopUT);
                    conic.epoch += shift;
                    var found = new List<SeamCrossingTracker.Crossing>();
                    var sample = new SeamCrossingTracker.Sample
                    {
                        Pid = 7, RecId = Transfer.RecordingId, Cycle = "u" + window.ToString(IC), HeadUT = live - shift, Shift = shift,
                        Conic = conic, Seed = seed, OnConic = true, Reaimed = true, Segments = Transfer.OrbitSegments,
                    };
                    tracker.Observe(HeldAt.HasValue ? sample : SeamCrossingTracker.OnStandingClock(sample, Unit, live), found);
                    said.AddRange(found.Select(c => SeamCrossingTracker.FormatCrossing(c)));
                }
                return said;
            }
        }

        private static Wait Load(StockReaimBodies stock, string fixture, double anchor, Action<Recording> edit = null)
        {
            Reset();
            ParsekLog.SuppressLogging = true;
            return new Wait { Name = fixture, Stock = n => stock[n],
                Unit = DepartureTurnLaneSyncTests.Unit(fixture, anchor, out Recording t, edit), Transfer = t };
        }

        // The loop as the game flies it: every window its own path.
        private static Wait LoadLane(LoopWorld world, string fixture, double anchor)
        {
            Reset();
            ParsekLog.SuppressLogging = true;
            return new Wait { Name = fixture, Stock = n => world[n],
                Unit = DepartureTurnLaneSyncTests.Unit(fixture, anchor, out Recording t, bodies: world.Bodies), Transfer = t };
        }

        // Every committed re-aimed unit with an arrival wait (the interbody route's needs its station alive), and
        // the landings and docks the fixtures have no recording of, built on their orbit arrivals.
        private static IEnumerable<Wait> EveryWait(StockReaimBodies stock, bool turn)
        {
            void Prepare()
            {
                Reset();
                ParsekLog.SuppressLogging = true;
                OrbitDepartureTurn.SwitchOffForTesting = !turn;
            }
            foreach (string fixture in FixtureCorpus.FixturesWithTrees())
            {
                Prepare();
                OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
                CommittedListOptimizer.RunOptimizationPass();
                List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
                List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
                CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
                IBodyInfo bodies = fixture == "interbody-route-recorded"
                    ? (IBodyInfo)new DescentTriggerDirectPathHazardTests.LiveStationBodies(1413036399u, 5400.0, "Duna")
                    : new OrbitArrivalTurnFixtureTests.RotatingStockBodies(gameYears: true);
                foreach (RecordingTree tree in trees)
                {
                    var mission = new Mission("m-" + tree.Id, tree.Id, fixture)
                    { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0 };
                    if (fixture == Eve3)
                        mission.LoopAnchorUT = Eve3Anchor;
                    if (MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0, bodies,
                            TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit unit)
                        && unit.IsReaim && unit.ArrivalHoldSeconds > 0.0)
                        yield return new Wait { Name = fixture, Unit = unit, Transfer = committed[unit.TransferMemberIndex], Stock = n => stock[n] };
                }
            }
            foreach (string fixture in new[] { "eve-orbit-recorded", "eeloo-orbit-recorded", "duna-direct-recorded",
                "moho-orbit-recorded", "dres-orbit-recorded", "jool-orbit-recorded" })
                foreach (DescentTriggerDirectPathHazardTests.Ending ending in new[]
                    { DescentTriggerDirectPathHazardTests.Ending.Landing, DescentTriggerDirectPathHazardTests.Ending.Dock })
                {
                    if (fixture == "jool-orbit-recorded" && ending == DescentTriggerDirectPathHazardTests.Ending.Landing)
                        continue; // no ground
                    Prepare();
                    DescentTriggerDirectPathHazardTests.Shape s = DescentTriggerDirectPathHazardTests.Build(fixture, 3, ending,
                        lowerOrbitRevs: ending == DescentTriggerDirectPathHazardTests.Ending.Landing ? 1 : 0);
                    if (s.U.Unit.ArrivalHoldSeconds > 0.0)
                        yield return new Wait { Name = fixture + "+" + ending, Unit = s.U.Unit,
                            Transfer = s.U.Committed[s.U.TransferMemberIndex], Stock = n => stock[n] };
                }
        }

        // catches: a wait on the Sun's side of the edge (the planet leaves by up to 48 spheres in one wait of
        // eve-gilly), or a ship moved when the wait starts or ends. An arrival that turns enters with no jump; one
        // that does not (a moon or a station decides where it has to be) still has the one jump of about a sphere
        // at the edge, at the entry and not at the wait's end (todo REAIM-SOI-EDGE-ARRIVAL-JUMP).
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheShipWaitsWithThePlanet_InEveryWindow(bool turn)
        {
            var seen = new List<string>();
            int arriveLater = 0;
            using (var stock = new StockReaimBodies(230.0))
                foreach (Wait x in EveryWait(stock, turn))
                {
                    int later = 0;
                    double near = double.MaxValue, far = 0.0, moved = 0.0, into = 0.0, outOf = 0.0, longest = 0.0, left = 0.0;
                    // Its approach is moved weeks earlier and the descent trigger times the landing from the parking
                    // orbit; nothing is drawn from the ship's orbits where this clock waits.
                    bool parking = x.Plan.DepartedFromHeliocentricPark;
                    for (long w = 0; w <= 20; w++)
                    {
                        double entry = x.Entry(w), wait = x.Seconds(w);
                        longest = Math.Max(longest, wait);
                        if (wait == 0.0)
                            continue; // its way in is turned instead (ReaimResolverStockOrbitTests.DirectLanding_*)
                        left = Math.Max(left, wait * x.Planet.orbit.getOrbitalVelocityAtUT(entry).magnitude / x.Planet.sphereOfInfluence);
                        for (int k = 0; k <= 40; k++)
                            Assert.Equal(x.Stand(w), x.Clock(entry + 1e-3 + (wait - 2e-3) * k / 40.0, out long c));
                        if (parking)
                            continue;
                        if (x.ArrivesLater(w))
                        {
                            later++;
                            FliesInWithoutAStep(x, entry, wait);
                            continue;
                        }
                        Vector3d first = x.FromPlanet(entry + 1e-3, out string body);
                        for (int k = 0; k <= 40; k++)
                        {
                            Vector3d at = x.FromPlanet(entry + 1e-3 + (wait - 2e-3) * k / 40.0, out body);
                            Assert.Equal(x.Plan.TargetBody, body);
                            near = Math.Min(near, at.magnitude);
                            far = Math.Max(far, at.magnitude);
                            moved = Math.Max(moved, (at - first).magnitude);
                        }
                        into = Math.Max(into, (x.FromPlanet(entry + 0.5, out _) - x.FromPlanet(entry - 0.5, out _)).magnitude);
                        outOf = Math.Max(outOf, (x.FromPlanet(entry + wait + 0.5, out _) - x.FromPlanet(entry + wait - 0.5, out _)).magnitude);
                    }
                    output.WriteLine(string.Format(IC, "{0} {1} period={2:F0} wait up to {3:F0} s, planet moves {4:F2} spheres in it | from planet {5:F5} to {6:F5}, moved {7:F6}, at the start {8:F5}, at the end {9:F5}, windows that arrive later {10}",
                        x.Name, x.Plan.TargetBody, x.Unit.ArrivalAlignPeriodSeconds, longest, left, parking ? double.NaN : near, far, moved, into, outOf, later));
                    seen.Add(x.Name);
                    Assert.Equal(x.Plan.LandingHold.EveryWindowTurns, longest == 0.0);
                    arriveLater += later;
                    if (parking || longest == 0.0 || near == double.MaxValue)
                        continue;
                    Assert.InRange(near, 0.9, 1.001);
                    Assert.InRange(far, 0.9, 1.001);
                    Assert.InRange(moved, 0.0, 1e-9);
                    Assert.InRange(outOf, 0.0, 0.001);
                    bool turns = x.Plan.LandingTurnEligible || x.Name.EndsWith("+Landing", StringComparison.Ordinal);
                    Assert.InRange(into, 0.0, turns ? 0.001 : 1.5);
                }
            Assert.Contains(Eve3, seen);
            Assert.Contains(DunaLanding, seen);
            Assert.Contains("interbody-route-recorded", seen);
            Assert.True(seen.Count >= 20, string.Join(" ", seen));
            Assert.True(arriveLater >= 100, arriveLater + " windows arrive later");
        }

        // The ship of a later arrival is on the Sun leg for the whole wait and flies it: from the planet it
        // moves by no more than its own way between two looks, into the wait, through it and over the edge.
        private static void FliesInWithoutAStep(Wait x, double entry, double wait)
        {
            Vector3d last = x.FromPlanet(entry - 2.0, out string body);
            Assert.Equal("Sun", body);
            double lastLive = entry - 2.0, first = double.NaN;
            foreach (double live in new[] { -1.0 - 1e-3, -1.0 + 1e-3, 1.0, 100.0 }.Concat(Enumerable.Range(1, 20).Select(k => k * wait / 20.0 - 1e-3))
                .Concat(new[] { wait + 1e-3, wait + 10.0 }).Where(t => t < wait - 1.0 || t > wait - 2e-3).OrderBy(t => t).Select(t => entry + t))
            {
                Vector3d at = x.FromPlanet(live, out body);
                double speed = (at - last).magnitude * x.Planet.sphereOfInfluence / Math.Max(live - lastLive, 1.0);
                if (double.IsNaN(first))
                    first = speed;
                else if (live - lastLive > 5.0)
                    Assert.InRange(speed, 0.5 * first, 2.0 * first);
                else
                    Assert.InRange((at - last).magnitude * x.Planet.sphereOfInfluence, 0.0, 5.0 * first * 1.5 + 1000.0);
                Assert.Equal(live < entry + wait ? "Sun" : x.Plan.TargetBody, body);
                last = at;
                lastLive = live;
            }
            Assert.InRange(last.magnitude, 0.9, 1.001);
        }

        // The flights of 2026-12-22 read ratio 0.0616 (V3L2, 2,949,980 m) and 0.0357 (V3L, 3,036,273 m) here:
        // the ship's last place on the Sun leg against the planet two warp steps later, while the ship waited on
        // the planet. One instant for both sides reads the edge at any warp; a wait on the Sun's side of the edge
        // still reads as the jump it is, at the wait's end.
        [Theory]
        [InlineData(DunaLanding, 0.0, 2949980.0)]
        [InlineData(Eve3, Eve3Anchor, 3036273.0)]
        public void TheCrossingCensus_ReadsTheEdge_WhateverTheWarp(string fixture, double anchor, double flownGap)
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                Wait x = Load(stock, fixture, anchor);
                double entry = x.Entry(0), wait = x.Seconds(0), speed = x.Planet.orbit.getOrbitalVelocityAtUT(entry).magnitude;
                output.WriteLine(fixture + " entry=" + entry.ToString("F1", IC) + " leaves=" + (entry + wait).ToString("F1", IC) + " wait=" + wait.ToString("F1", IC)
                    + " planet speed=" + speed.ToString("F1", IC) + " m/s, so the flown gap is " + (flownGap / speed).ToString("F1", IC) + " s of it");
                // The flown gap is a warp step's worth of the planet's way, not the wait's.
                Assert.InRange(flownGap / speed, 200.0, 420.0);
                // The map's orbit follows a frame late, so two steps of the clock must stay under MaxReadPastLegSeconds.
                foreach (double step in new[] { 0.5, 1.0, 20.0, 200.0, 290.0 })
                {
                    IEnumerable<double> Frames(double phase)
                    {
                        for (double t = entry - 5 * step + phase * step; t < entry + wait + 5 * step; t += step)
                            yield return t;
                    }
                    foreach (double phase in new[] { 0.05, 0.5, 0.95 })
                    {
                        string c = Assert.Single(x.Fly(Frames(phase)));
                        output.WriteLine("  step " + step.ToString(IC) + " s: " + c);
                        Assert.Matches("from=Sun to=" + x.Plan.TargetBody + " verdict=clean ratio=0\\.00[0-4]", c);
                    }
                }
                x.HeldAt = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(x.Arrival) - 1);
                string late = Assert.Single(x.Fly(Enumerable.Range(0, 400).Select(i => entry - 1000.0 + i * (wait + 2000.0) / 399.0)));
                output.WriteLine("  short of the leg: " + late);
                double ratio = double.Parse(Regex.Match(late, "verdict=jump ratio=([0-9.]+)").Groups[1].Value, IC);
                Assert.InRange(ratio, 0.7 * wait * speed / x.Planet.sphereOfInfluence, 1.3 * wait * speed / x.Planet.sphereOfInfluence);
            }
        }

        // V3L 2026-12-23_0026: the ghost's loop shift is registered each half second, so while the clock waits the
        // instant the census reads runs on for 25 s at 50x and then falls back. That is one flight all the way:
        // taken for a new launch each time, it counted every edge of the flight again (60 unmeasured ones).
        [Theory]
        [InlineData(DunaLanding, 0.0)]
        [InlineData(Eve3, Eve3Anchor)]
        public void AWaitingShip_IsOneFlight_WhileItsShiftLagsTheClock(string fixture, double anchor)
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                Wait x = Load(stock, fixture, anchor);
                double entry = x.Entry(0), leaves = entry + x.Seconds(0);
                // The offset is registered at least every 30 s of game time.
                foreach ((int refresh, double step) in new[] { (2, 1.0), (7, 1.0), (28, 1.0), (3, 10.0), (2, 29.0) })
                    {
                        var lives = new List<double>();
                        for (double t = Math.Max(entry - 300.0, leaves - 3000.0 * step); t < leaves + 600.0; t += step)
                            lives.Add(t);
                        List<string> said = x.Fly(lives, refreshFrames: refresh);
                        output.WriteLine(fixture + " refresh " + refresh + " step " + step.ToString(IC) + ": " + said.Count + "\n  " + string.Join("\n  ", said.Take(5)));
                        Assert.Matches("from=Sun to=" + x.Plan.TargetBody + " verdict=clean ", Assert.Single(said));
                    }
            }
        }

        // The landing lanes' warp steps while their tracers are on, flown over the unit clock: frames on both
        // sides of both ends of the wait, and the clean crossing the specs ask for. With the ship waiting on the
        // Sun's side of the edge the same steps must fail them.
        [Theory]
        [InlineData("V3L-eve3-landing-loop.toml", Eve3, Eve3Anchor)]
        [InlineData("V3L2-duna-landing-loop.toml", DunaLanding, 0.0)]
        [InlineData("V3A-duna-aerocapture-loop.toml", "duna-aerocapture-recorded", 0.0)]
        [InlineData("V3P-duna-long-park-landing-loop.toml", "duna-long-park-landing-recorded", 0.0)]
        public void TheLandingLanes_CrossBothEndsOfTheWait_AndReadACleanEdge(string specName, string fixture, double anchor)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(specName);
            Assert.Contains("fixtures/saves/" + fixture + "\"", spec);
            using (LoopWorld world = LoopWorld.StockAsTheGameReadsIt())
            {
                Wait x = LoadLane(world, fixture, anchor);
                Assert.NotNull(x.Unit.PathClock);
                double Live(double loopUT)
                {
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(x.Unit, x.Unit.ReaimSchedule.Value.DepartureUTForWindow(0) + 1.0, loopUT, out double live));
                    return live;
                }
                double entry = Live(x.Stand(0)), leaves = Live(x.Arrival);
                string target = x.Plan.TargetBody;
                bool Mine(string p) => p.Contains("from=Sun to=" + target + " verdict=");
                string required = Assert.Single(DepartureTurnLaneSyncTests.Patterns(spec, "required"), Mine);
                string forbidden = Assert.Single(DepartureTurnLaneSyncTests.Patterns(spec, "forbidden"), Mine);
                Assert.Contains("recId=[\\w-]+ ", required);

                var frames = new List<double>();
                bool traced = false;
                double at = double.NaN;
                foreach (Match m in Regex.Matches(spec, @"\n  \{ cmd = ""(WarpToUT|SetSetting)"", +args = \{ (?:ut = ""([0-9.]+)"", maxRate = ""([0-9]+)""|name = ""(\w+)"", +value = ""(\w+)"")"))
                {
                    if (m.Groups[1].Value == "SetSetting")
                    {
                        if (m.Groups[4].Value == "mapRenderTracing")
                            traced = m.Groups[5].Value == "true";
                        continue;
                    }
                    double to = double.Parse(m.Groups[2].Value, IC), rate = double.Parse(m.Groups[3].Value, IC);
                    // Both ends of the wait at 50x or slower, two minutes or more to each side.
                    foreach (double end in new[] { entry, leaves })
                        if (at <= end && end < to)
                        {
                            Assert.True(traced, "not traced");
                            Assert.InRange(rate, 1.0, 50.0);
                            Assert.InRange(end - at, 120.0, 600.0);
                            Assert.InRange(to - end, 120.0, 600.0);
                        }
                    if (traced)
                        for (double t = at; t < to; t += rate * 0.04) // two physics steps to a frame
                            frames.Add(t);
                    at = to;
                }
                List<string> said = x.Fly(frames);
                output.WriteLine(specName + " entry=" + entry.ToString("F1", IC) + " leaves=" + leaves.ToString("F1", IC)
                    + "\n  " + string.Join("\n  ", said));
                Assert.Single(said, l => Regex.IsMatch(l, required));
                Assert.DoesNotContain(said, l => Regex.IsMatch(l, forbidden));
                x.HeldAt = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(x.Arrival) - 1);
                said = x.Fly(frames);
                output.WriteLine("  short of the leg: " + string.Join("\n  ", said));
                Assert.DoesNotContain(said, l => Regex.IsMatch(l, required));
                Assert.Single(said, l => Regex.IsMatch(l, forbidden));
            }
        }

        // catches: the clock standing one rounding step before the arrival. Eve 3 has a parking orbit cut out
        // before it leaves Kerbin; a parking orbit millimetres wider gives a cut whose arrival does not survive
        // taking the cut and the span start off and putting them back.
        [Fact]
        public void AnArrivalThatRoundsShort_IsStillWaitedOnAtThePlanet()
        {
            using (var stock = new StockReaimBodies(230.0))
            {
                Wait plain = Load(stock, Eve3, Eve3Anchor);
                Assert.NotEmpty(plain.Unit.LoiterCuts);
                Wait x = null;
                int k = 0;
                bool RoundsShort(Wait y) => GhostPlaybackLogic.DecompressSpanUT(y.Unit.SpanStartUT
                    + (GhostPlaybackLogic.CompressSpanUT(y.Arrival, y.Unit.LoiterCuts) - y.Unit.SpanStartUT), y.Unit.LoiterCuts) < y.Arrival;
                Assert.False(RoundsShort(plain));
                do
                {
                    Assert.True(++k < 200, "no flight rounds short");
                    x = Load(stock, Eve3, Eve3Anchor, r =>
                    {
                        for (int i = 0; i < r.OrbitSegments.Count; i++)
                        {
                            OrbitSegment o = r.OrbitSegments[i];
                            if (o.bodyName == "Kerbin")
                                o.semiMajorAxis *= 1.0 + k * 1e-10;
                            r.OrbitSegments[i] = o;
                        }
                    });
                } while (!RoundsShort(x));
                output.WriteLine("k=" + k + " cut " + plain.Unit.LoiterCuts[0].LengthSeconds.ToString("R", IC) + " -> " + x.Unit.LoiterCuts[0].LengthSeconds.ToString("R", IC));
                double moved = x.Arrival;
                Assert.Equal(plain.Arrival, moved);
                for (long w = 0; w <= 20; w++)
                {
                    double entry = x.Entry(w), wait = x.Seconds(w);
                    foreach (double f in new[] { 0.001, 0.25, 0.5, 0.75, 0.999 })
                    {
                        double at = entry + wait * f;
                        Assert.Equal(x.Stand(w), x.Clock(at, out long window));
                        Assert.Equal(w, window);
                        // The delivery clock is the same clock.
                        Assert.True(Parsek.Logistics.RouteLoopClock.TryGetRouteLoopState(x.Unit, at, out double routed, out _, out _));
                        Assert.Equal(x.Stand(w), routed);
                    }
                    double dist = x.FromPlanet(entry + wait + 1e-3, out string body).magnitude;
                    Assert.Equal("Eve", body);
                    Assert.InRange(dist, 0.99, 1.001);
                    // The landing comes when it came: the wait's length is untouched.
                    double after = 3600.0;
                    Assert.InRange(x.Clock(entry + wait + after, out _) - (moved + after), -1e-5, 1e-5);
                    Assert.InRange(entry + wait - plain.Entry(w) - plain.Seconds(w), -0.01, 0.01);
                }
            }
        }

        // The same over made-up missions, both copies of the clock: how many of them round short, and none waits short.
        [Fact]
        public void NoWait_StandsBeforeTheArrival_ForAnyCutOrSpan()
        {
            var random = new Random(20261222);
            int roundShort = 0;
            const int missions = 20000;
            for (int i = 0; i < missions; i++)
            {
                double start = random.NextDouble() * 1e7, arrival = start + 1e6 + random.NextDouble() * 2e7, end = arrival + 5e5;
                var cuts = new List<GhostPlaybackLogic.LoopCut> { new GhostPlaybackLogic.LoopCut
                    { StartUT = start + 100.0 + random.NextDouble() * 5000.0, LengthSeconds = 1000.0 + random.NextDouble() * 9e5 } };
                double phase = GhostPlaybackLogic.CompressSpanUT(arrival, cuts) - start, hold = 60000.0;
                double plain = GhostPlaybackLogic.DecompressSpanUT(start + phase, cuts);
                if (plain < arrival)
                    roundShort++;
                double anchor = end + 1000.0, cadence = 5e7;
                Assert.True(GhostPlaybackLogic.TryComputeSpanLoopUT(anchor + phase + 0.5 * hold, anchor, start, end, cadence,
                    out double loopUT, out _, out _, null, cuts, hold, arrival, double.NaN));
                Assert.Equal(Math.Max(plain, arrival), loopUT);
                double second = GhostPlaybackLogic.ComputeBoundaryOverlapSecondaryLoopUT(
                    phase + 0.5 * hold + cadence, cadence, 1000.0, 10.0, cuts, start, end - start - cuts[0].LengthSeconds, hold, arrival);
                Assert.Equal(Math.Max(plain, arrival), second);
                // Off the wait nothing is touched: bit for bit the plain mapping.
                foreach (double p in new[] { phase * 0.5, phase - 1.0, phase + 1.0, phase + 1e5 })
                    Assert.Equal(GhostPlaybackLogic.DecompressSpanUT(start + p, cuts),
                        GhostPlaybackLogic.RecordedUTPastArrivalHold(p, phase, hold, arrival, start, cuts));
                Assert.Equal(plain, GhostPlaybackLogic.RecordedUTPastArrivalHold(phase, double.NaN, 0.0, double.NaN, start, cuts));
            }
            output.WriteLine(roundShort + " of " + missions + " round short");
            Assert.InRange(roundShort, missions / 100, missions / 10);
        }
    }
}
