using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.MapRender;
using Parsek.Reaim;
using Parsek.Tests.Generators;
using Parsek.Tests.LoopRules;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Lane V3M and its <c>moho-direct-landing</c> preset before any flight.
    /// </summary>
    [Collection("Sequential")]
    public class MohoLandingLaneTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        // The lane's clock when it switches the loop on, a few seconds after its jump past the recorded flight.
        private const double SwitchOnUT = 4350010.0;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public MohoLandingLaneTests(ITestOutputHelper output)
        {
            this.output = output;
            Reset();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            OptimizerRepeatPassSweepTests.Reset();
        }

        // The preset's recording as a load gives it.
        private static Recording LoadPreset(out RecordingTree tree)
        {
            RecordingBuilder b = MohoDirectLandingFixture.BuildRecording();
            tree = ScenarioWriter.MaterializeTree(new[] { b });
            Recording rec = tree.Recordings[MohoDirectLandingFixture.RecordingId];
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(b.BuildTrajectoryNode(), rec);
            OrbitSegmentCheckpointBridge.EnsureCheckpointSectionsForTopLevelOrbitSegments(rec, markDirty: false);
            return rec;
        }

        private static GhostPlaybackLogic.LoopUnit Unit(double switchOnUT, IBodyInfo bodies, out Recording rec)
        {
            rec = LoadPreset(out RecordingTree tree);
            var mission = new Mission("m-moho", tree.Id, MohoDirectLandingFixture.VesselName)
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0,
                LoopAnchorUT = switchOnUT, LoopTrueWindowsFromUT = switchOnUT,
            };
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, new List<RecordingTree> { tree },
                new List<Recording> { rec }, 30.0, bodies,
                TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit unit));
            Assert.True(unit.IsReaim);
            Assert.NotNull(unit.PathClock); // every window its own path, as the game flies them
            return unit;
        }

        private sealed class Window
        {
            internal long Index;
            internal string Way;
            internal double Psi, Wait, Later, Launch, Entry, CoastEnd, Touchdown;
            internal List<OrbitSegment> Segments;
        }

        private static string Token(string line, string key) => Regex.Match(line, @"\b" + key + @"=(\S+)").Groups[1].Value;

        private static double Live(GhostPlaybackLogic.LoopUnit unit, long w, double recordedUT)
        {
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, unit.LaunchUTForCycle(w) + 1.0, recordedUT, out double live));
            return live;
        }

        private Window Resolve(GhostPlaybackLogic.LoopUnit unit, Recording rec, long w)
        {
            Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments), rec.OrbitSegments,
                unit.ReaimPlan.Value, unit.ReaimSchedule.Value, w, out List<OrbitSegment> segs, out _));
            string line = Assert.Single(lines, l => l.Contains("landing place: member=" + rec.RecordingId + " window=" + w.ToString(IC) + " "));
            double coastEnd = rec.OrbitSegments.Last().endUT, arrival = unit.ReaimPlan.Value.RecordedArrivalUT;
            return new Window
            {
                Index = w, Way = Token(line, "way"), Psi = double.Parse(Token(line, "psi"), IC), Wait = double.Parse(Token(line, "wait"), IC),
                Launch = unit.LaunchUTForCycle(w), Later = unit.ReaimSchedule.Value.TofForWindow(w) - unit.ReaimSchedule.Value.TofSeconds,
                Entry = Live(unit, w, arrival + 1.0) - 1.0, CoastEnd = Live(unit, w, coastEnd),
                Touchdown = Live(unit, w, coastEnd + MohoDirectLandingFixture.DescentSeconds), Segments = segs,
            };
        }

        [Fact]
        public void ThePreset_IsTheRecordedFlight_ThenADescentThatLeavesItsLastCoastWhereItEnds()
        {
            List<TrackSection> flown = MohoDirectLandingFixture.FlownSections();
            OrbitSegment coast = MohoDirectLandingFixture.LastCoast(flown);
            Assert.Equal("Moho", coast.bodyName);
            Recording rec = LoadPreset(out RecordingTree tree);
            Assert.Equal(MohoDirectLandingFixture.TreeId, tree.Id);
            Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
            Assert.Null(rec.VesselSnapshot);
            Assert.NotNull(rec.GhostVisualSnapshot);

            // The recorded orbits, untouched, at their own times.
            List<OrbitSegment> orbits = flown.Where(s => s.checkpoints != null).SelectMany(s => s.checkpoints).ToList();
            Assert.Equal(18, orbits.Count);
            Assert.Equal(orbits.Select(o => (o.bodyName, o.startUT, o.endUT, o.semiMajorAxis, o.eccentricity, o.meanAnomalyAtEpoch)),
                rec.OrbitSegments.Select(o => (o.bodyName, o.startUT, o.endUT, o.semiMajorAxis, o.eccentricity, o.meanAnomalyAtEpoch)));

            List<TrajectoryPoint> down = rec.Points.Where(p => p.ut >= coast.endUT - 1e-6).ToList();
            Vector3d leaves = MohoDirectLandingFixture.OverGround(coast, coast.endUT, coast.endUT);
            Vector3d Fixed(TrajectoryPoint p)
            {
                double la = p.latitude * Math.PI / 180.0, lo = p.longitude * Math.PI / 180.0, r = p.altitude + 250000.0;
                return new Vector3d(r * Math.Cos(la) * Math.Cos(lo), r * Math.Cos(la) * Math.Sin(lo), r * Math.Sin(la));
            }
            Assert.True((Fixed(down[0]) - leaves).magnitude < 0.01, "leaves the coast " + (Fixed(down[0]) - leaves).magnitude.ToString("R", IC) + " m off");
            for (int i = 1; i < down.Count; i++)
            {
                Assert.True(down[i].altitude <= down[i - 1].altitude, "climbs at " + down[i].ut.ToString("R", IC));
                Assert.Equal("Moho", down[i].bodyName);
            }
            // The recorded ground: the recorded sample before the coast's last stretch stands on the recorded orbit
            // under the same ground angle, so the descent stands on the real ground too.
            TrajectoryPoint sample = rec.Points.Last(p => p.bodyName == "Moho" && p.ut < coast.startUT);
            OrbitSegment before = rec.OrbitSegments.Last(o => o.bodyName == "Moho" && o.endUT <= sample.ut + 1.0 && o.endUT - o.startUT > 100.0);
            Assert.True(Math.Abs(sample.ut - coast.startUT) < 60.0 && before.endUT < coast.startUT);
            Assert.True((Fixed(sample) - MohoDirectLandingFixture.OverGround(coast, sample.ut, sample.ut)).magnitude < 5000.0);
            Assert.Equal(MohoDirectLandingFixture.SiteTerrainHeight, down.Last().altitude - down.Last().recordedGroundClearance, 6);
        }

        // catches: a load that cuts the row, which gives the transfer a new id and breaks every pin on it.
        [Fact]
        public void ALoad_KeepsThePresetOneRow()
        {
            LoadPreset(out RecordingTree tree);
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording r in tree.Recordings.Values)
                RecordingStore.AddRecordingWithTreeForTesting(r);
            CommittedListOptimizer.RunOptimizationPass();
            Assert.Equal(new[] { MohoDirectLandingFixture.RecordingId }, RecordingStore.CommittedRecordings.Select(r => r.RecordingId));

            // The stamp is what keeps it whole: under the first rules the same row is cut.
            tree.Recordings.Values.Single().SplitRuleVersion = 1;
            CommittedListOptimizer.RunOptimizationPass();
            Assert.True(RecordingStore.CommittedRecordings.Count > 1);
        }

        // catches: windows sent on a path from the side the landing place is not on, where one from the right side was open
        // (then 11 of the 21 jump; the 8 have none within the time and price of rule G7).
        [Fact]
        public void MostWindows_ComeInOnTheSideOfTheLandingPlace()
        {
            using (LoopWorld stock = LoopWorld.StockAsTheGameReadsIt())
            {
                GhostPlaybackLogic.LoopUnit unit = Unit(SwitchOnUT, stock.Bodies, out Recording rec);
                List<string> ways = Enumerable.Range(0, 21).Select(w => Resolve(unit, rec, w).Way).ToList();
                output.WriteLine(string.Join(" ", ways));
                int jump = ways.Count(w => w == "turned-way-in-edge-jump");
                output.WriteLine(jump + " of 21 jump");
                Assert.InRange(jump, 0, 8);
            }
        }

        /// <summary>
        /// The looped preset flies every window straight in: nothing waits at Moho's edge, the way in is turned
        /// to the recorded landing place, and the coast ends where the recorded descent begins, over the same
        /// ground, in windows 0 to 3. The numbers of windows 0 and 2 are the lane's.
        /// </summary>
        [Fact]
        public void EveryWindow_TurnsItsWayInToTheRecordedGround_AndWaitsForNothing()
        {
            using (LoopWorld stock = LoopWorld.StockAsTheGameReadsIt())
            {
                GhostPlaybackLogic.LoopUnit unit = Unit(SwitchOnUT, stock.Bodies, out Recording rec);
                ReaimMissionPlan plan = unit.ReaimPlan.Value;
                Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
                Assert.True(plan.LandingHold.EveryWindowTurns);
                Assert.False(unit.IsCadenceReserved);
                Assert.Equal(2918346.3815, unit.CadenceSeconds, 3);
                Assert.Contains(lines, l => l.Contains("landing turn ELIGIBLE (Kerbin->Moho)"));
                Assert.DoesNotContain(lines, l => l.Contains("landing cadence RESERVED"));

                TrajectoryPoint first = rec.Points.First(p => p.ut >= rec.OrbitSegments.Last().endUT - 1e-6);
                var flown = new List<Window>();
                for (long w = 0; w <= 3; w++)
                {
                    Window x = Resolve(unit, rec, w);
                    flown.Add(x);
                    output.WriteLine(string.Format(IC, "w{0} way={1} psi={2:F3} wait={3:F1} launch={4:F1} entry={5:F1} coastEnd={6:F1} touchdown={7:F1} later={8:F1}",
                        w, x.Way, x.Psi, x.Wait, x.Launch, x.Entry, x.CoastEnd, x.Touchdown, x.Later));
                    Assert.StartsWith("turned-way-in", x.Way);
                    Assert.Equal(0.0, x.Wait);
                    double before = Live(unit, w, plan.RecordedArrivalUT - 1.0);
                    // Nothing waits: only a window that flies longer arrives after its clock got there, by just that much.
                    Assert.InRange(x.Entry - before - (x.Later > 0.0 ? 1.0 + x.Later : 0.0), -0.01, 0.01);

                    // The ground: where the turned coast leaves the ship is where the recorded descent takes it.
                    TrajectoryPoint at = MohoDirectLandingFixture.Sample(first.ut, MohoDirectLandingFixture.OverGround(
                        x.Segments.Last(s => s.bodyName == "Moho"), first.ut, x.CoastEnd));
                    Assert.Equal(first.latitude, at.latitude, 4);
                    Assert.Equal(first.longitude, at.longitude, 4);
                    Assert.InRange(at.altitude - first.altitude, -1.0, 1.0);
                }
                // Same ground under the touchdown as in the recording: the shift is the turn, whole days aside.
                foreach (Window x in flown)
                {
                    double shift = x.Touchdown - (rec.EndUT - MohoDirectLandingFixture.StaySeconds) - x.Psi / 360.0 * 1210000.0;
                    double off = shift - Math.Round(shift / 1210000.0) * 1210000.0;
                    Assert.True(Math.Abs(off) < 0.0005 / 360.0 * 1210000.0 + 0.01, "w" + x.Index + " " + off.ToString("R", IC));
                }

                Assert.Equal(new[] { "turned-way-in", "turned-way-in", "turned-way-in-edge-jump", "turned-way-in-edge-jump" }, flown.Select(x => x.Way));
                Assert.Equal(new[] { -51.100, 46.338, -76.909 }, flown.Take(3).Select(x => x.Psi));
                Assert.Equal(new[] { 6153348.7, 9286115.8, 12116600.0 }, flown.Take(3).Select(x => Math.Round(x.Launch, 1)));
                Assert.Equal(new[] { 8758774.7, 11506273.2, 14722025.9 }, flown.Take(3).Select(x => Math.Round(x.Entry, 1)));
                Assert.Equal(new[] { 8762276.0, 11509774.5, 14725527.3 }, flown.Take(3).Select(x => Math.Round(x.Touchdown, 1)));
            }
        }

        private const string Lane = "V3M-moho-landing-loop.toml";
        // One launch of each kind of way in; launch 1 is of the first kind again.
        private static readonly long[] Flown = { 0L, 2L };

        private sealed class Stop
        {
            internal double At, Rate;
            internal bool Traced, OnMap;
        }

        // The lane's warps: past the departure with the tracers off, then Moho's edge at 50x from 300 s before to
        // 300 s after, the 14 s between the two last coasts at 50x (one frame at 1000x), and beside the ship from
        // 60 s before it leaves the coast.
        private static List<Stop> Stops(GhostPlaybackLogic.LoopUnit unit, Recording rec)
        {
            List<OrbitSegment> coasts = rec.OrbitSegments.Where(o => o.bodyName == "Moho").ToList();
            double burn = coasts[coasts.Count - 2].endUT, arrival = unit.ReaimPlan.Value.RecordedArrivalUT;
            var stops = new List<Stop>();
            foreach (long w in Flown)
            {
                double Off(double recordedUT) => Math.Round(Live(unit, w, recordedUT) - unit.PhaseAnchorUT);
                double edge = Off(arrival + 1.0) - 1.0, leaves = Off(coasts.Last().endUT);
                void Add(double at, double rate, bool traced = true, bool onMap = true)
                    => stops.Add(new Stop { At = at, Rate = rate, Traced = traced, OnMap = onMap });
                Add(Off(unit.ReaimPlan.Value.RecordedDepartureUT + 1.0) + 200000.0, 100000.0, traced: false);
                Add(edge - 300.0, 100000.0);
                Add(edge + 300.0, 50.0);
                Add(Off(burn) - 60.0, 1000.0);
                Add(Off(burn) + 60.0, 50.0);
                Add(leaves - 60.0, 1000.0);
                Add(leaves + 60.0, 10.0, onMap: false);
                if (w != 0)
                    continue;
                Add(leaves + MohoDirectLandingFixture.DescentSeconds - 120.0, 50.0, onMap: false);
                Add(leaves + MohoDirectLandingFixture.DescentSeconds + 30.0, 10.0, onMap: false);
            }
            return stops;
        }

        // The ghost on every frame of the traced warps with the map open (0.02 to 0.04 s a frame), through the map's
        // crossing census and the flight view's teleport check; returns the teleports by launch.
        private Dictionary<long, int> Fly(GhostPlaybackLogic.LoopUnit unit, Recording rec, LoopWorld stock,
            IReadOnlyList<Stop> stops, double frameSeconds)
        {
            var geometry = new ReaimKeptFirstLegLaneSpecTests.StockGeometry(n => stock[n]);
            var census = new SeamCrossingTracker(geometry);
            var raised = new Dictionary<long, int> { { 0L, 0 }, { 2L, 0 } };
            Vector3d lastPlace = default(Vector3d);
            double lastLive = double.NaN, lastHead = double.NaN;
            int frame = 0, lastFrame = -1, lastLeg = -1;
            for (int k = 1; k < stops.Count; k++)
            {
                if (!stops[k].Traced || !stops[k].OnMap)
                    continue;
                for (double at = stops[k - 1].At; at <= stops[k].At; at += stops[k].Rate * frameSeconds)
                {
                    frame++;
                    double live = unit.PhaseAnchorUT + at;
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double head, out long cycle));
                    // While the clock stands before the edge the ship flies on round the Sun.
                    double lead = GhostPlaybackLogic.ComputeUnitLoopFrame(unit, live).CoastLeadSeconds;
                    Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                        unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments), rec.OrbitSegments,
                        unit.ReaimPlan.Value, unit.ReaimSchedule.Value, cycle, out List<OrbitSegment> segs, out _));
                    int i = MapRenderProbe.FindCoveringOrbitSegmentIndex(segs, head);
                    if (i < 0)
                        continue; // on recorded samples
                    OrbitSegment leg = segs[i], drawn = leg;
                    drawn.epoch += live - head - lead;
                    var found = new List<SeamCrossingTracker.Crossing>();
                    census.Observe(SeamCrossingTracker.OnStandingClock(new SeamCrossingTracker.Sample
                    {
                        Pid = 100000, RecId = rec.RecordingId, Cycle = "u" + cycle.ToString(IC), HeadUT = head + lead, Shift = live - head - lead,
                        Conic = drawn, Seed = leg, OnConic = true, Reaimed = true, Segments = rec.OrbitSegments,
                    }, unit, live), found);
                    lines.AddRange(found.Select(c => "[Parsek][VERBOSE][MapRender] " + SeamCrossingTracker.FormatCrossing(c)));
                    if (census.TryGetJoin(out SeamCrossingTracker.Join join))
                        lines.Add("[Parsek][VERBOSE][MapRender] " + SeamCrossingTracker.FormatJoin(join));

                    // The flight view's world stands on Kerbin, where the lane's ship is.
                    Vector3d place = geometry.Place(leg, head + lead, live) - stock["Kerbin"].orbit.getRelativePositionAtUT(live);
                    double speed = leg.bodyName == "Sun" ? 0.0 : stock[leg.bodyName].orbit.getOrbitalVelocityAtUT(live).magnitude;
                    if (lastFrame >= 0 && i != lastLeg && GhostRenderTrace.IsLoopSeamTeleport((place - lastPlace).magnitude,
                            speed + ParsekFlightGhostPositioner.LoopSeamGhostSpeedAllowanceMps, live - lastLive, frame, lastFrame, -1, head - lastHead))
                    {
                        raised[cycle]++;
                        // TrackLoopSeamTeleport's wording.
                        lines.Add("[Parsek][INFO][GhostRenderTrace] phase=Anomaly reason=loop-seam-teleport member=0 seg=" + lastLeg + "->" + i
                            + " body=" + leg.bodyName + " jump=" + (place - lastPlace).magnitude.ToString("F0", IC) + "m soi=9646663m reaim=true");
                        output.WriteLine(lines.Last());
                    }
                    lastPlace = place; lastLive = live; lastHead = head; lastFrame = frame; lastLeg = i;
                }
            }
            lines.Add("[Parsek][VERBOSE][MapRender] " + census.FormatCensus());
            return raised;
        }

        /// <summary>The lane's stops are the unit's own numbers, and each of its patterns reads a line the code
        /// writes for it: a wrong number or pattern reds here instead of costing a flight.</summary>
        [Fact]
        public void V3M_StopsAtBothEdges_AndItsPatternsReadTheCodesOwnLines()
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(Lane);
            using (LoopWorld stock = LoopWorld.StockAsTheGameReadsIt())
            {
                GhostPlaybackLogic.LoopUnit unit = Unit(SwitchOnUT, stock.Bodies, out Recording rec);
                List<Stop> stops = Stops(unit, rec);
                output.WriteLine("anchor " + unit.PhaseAnchorUT.ToString("R", IC) + " cadence " + unit.CadenceSeconds.ToString("R", IC));
                foreach (Stop s in stops)
                    output.WriteLine("  +" + s.At.ToString("F0", IC) + " @" + s.Rate.ToString("F0", IC));
                // The step is one teleport of the flight view at launch 2's edge and none at launch 0's, at any frame rate.
                foreach (double frameSeconds in new[] { 0.02, 0.0333, 0.04 })
                {
                    Dictionary<long, int> raised = Fly(unit, rec, stock, stops, frameSeconds);
                    Assert.Equal(0, raised[0]);
                    Assert.Equal(1, raised[2]);
                }
                Assert.Contains("\nallowedAnomalies = [\"loop-seam-teleport\"]\n", spec);

                Assert.Equal(stops.Select(s => (s.At, s.Rate)), Regex.Matches(spec,
                        "(?m)^  \\{ cmd = \"WarpToUT\", args = \\{ ut = \"\\$\\{mc\\.phaseAnchorUt\\+(\\d+)\\}\", maxRate = \"(\\d+)\"")
                    .Cast<Match>().Select(m => (double.Parse(m.Groups[1].Value, IC), double.Parse(m.Groups[2].Value, IC))));
                Assert.Contains("injectedRecordings = \"moho-direct-landing\"", spec);
                Assert.Equal(2, Regex.Matches(spec, Regex.Escape("{ cmd = \"FarWatch\", args = { op = \"start\", tree = \""
                    + MohoDirectLandingFixture.TreeId + "\", mode = \"follow\" }")).Count);
                // The loop is switched on past the recorded flight, and the same launch comes next for days around that.
                double jump = double.Parse(Regex.Match(spec, "\"TimeJump\", args = \\{ ut = \"(\\d+)\"").Groups[1].Value, IC);
                Assert.InRange(SwitchOnUT - jump, 1.0, 60.0);
                Assert.True(jump > rec.EndUT);
                Assert.Equal(unit.PhaseAnchorUT, Unit(SwitchOnUT + 100000.0, stock.Bodies, out _).PhaseAnchorUT);

                // Lines only a running game writes, in the code's own wording.
                double relaunch = MissionsWindowUI.ComputeNextRelaunchUT(unit, SwitchOnUT);
                Assert.Equal(6153348.7, relaunch, 1);
                lines.Add("missionconfig applied: mission='Moho Direct Lander' tree=" + MohoDirectLandingFixture.TreeId
                    + " loop=True intervalSeconds=0 anchorUt=4350010 unitBuilt=True phaseAnchorUt=" + unit.PhaseAnchorUT.ToString("R", IC));
                lines.Add("startloopplayback initiated: mission='Moho Direct Lander' tree=" + MohoDirectLandingFixture.TreeId
                    + " relaunchUt=" + relaunch.ToString("R", IC) + " nowUt=4350010");
                lines.Add("FastForwardToEventUT: jumping to UT=" + relaunch.ToString("F1", IC));
                lines.Add("[Parsek][INFO][FarWatch] follow body=Moho recordingBody=Moho match=True rec=#0 mainBody=Moho source=x");
                lines.Add("[Parsek][INFO][FarWatch] " + FarWatchTransitions.FormatGhostDeviationLine(12.3, 400, 2, rec.RecordingId));
                lines.Add("[Parsek][VERBOSE][MapRenderTrace] " + SeamEndpointOracle.FormatPassSummary(1, 0, null));

                foreach (string l in lines.Where(l => l.Contains("seam-") || l.Contains("[Reaim]")))
                    output.WriteLine(l);
                List<string> required = DepartureTurnLaneSyncTests.Patterns(spec, "required"),
                    forbidden = DepartureTurnLaneSyncTests.Patterns(spec, "forbidden");
                Assert.Equal(13, required.Count);
                Assert.Equal(23, forbidden.Count);
                foreach (string p in required)
                    Assert.True(lines.Any(l => Regex.IsMatch(l, p)), "no line for " + p);
                foreach (string p in forbidden)
                    Assert.False(lines.Any(l => Regex.IsMatch(l, p)), "a good run writes " + p);
                const string id = MohoDirectLandingFixture.RecordingId;
                foreach (string bad in new[]
                {
                    LandingAim.FormatLine(id, 0, LandingWay.WaitAtEdge, -51.100, 213483.1, 1.0, 2.0, null),
                    LandingAim.FormatLine(id, 2, LandingWay.JumpsFromCentre, -76.909, 0.0, 1.0, 2.0, "unreachable-plane"),
                    LandingAim.FormatLine(id, 2, LandingWay.KeepsRecordedPath, -76.909, 0.0, double.NaN, double.NaN, "no-path"),
                    LandingAim.FormatLine(id, 2, LandingWay.JumpsAtEdge, -76.909, 12.5, 1.0, 2.0, "not-inbound"),
                    "MissionLoopUnit: mission='x' landing cadence RESERVED Kerbin->Moho",
                    "MissionLoopUnit: mission='x' ground launch Kerbin->Moho keeps whole days: reason=no-room",
                    "MissionLoopUnit: mission='x' ground launch turn not eligible reason=parked: leaves Kerbin on whole days of it",
                    "seam-crossing pid=1 recId=0a cycle=u0 from=Sun to=Moho verdict=jump ratio=1.5801 tol=",
                    "seam-crossing pid=1 recId=0a cycle=u2 from=Sun to=Moho verdict=jump ratio=0.9995 tol=",
                    "seam-crossing pid=1 recId=0a cycle=u2 from=Sun to=Moho verdict=clean ratio=0.0001 tol=",
                    "seam-crossing pid=1 recId=0a cycle=u2 from=Sun to=Moho verdict=unmeasured why=x ratio=n/a",
                    "phase=Anomaly reason=loop-seam-teleport member=0 seg=12->13 body=Moho jump=9646663m soi=9646663m reaim=true",
                    "phase=Anomaly reason=loop-seam-teleport member=0 seg=3->4 body=Sun jump=15240000m soi=NaNm reaim=true",
                    "seam-join pid=1 recId=0a cycle=u0 body=Sun verdict=gap gap=5000m",
                    SeamEndpointOracle.FormatPassSummary(1, 1, null),
                    FarWatchTransitions.FormatGhostDeviationLine(41234.5, 400, 2, id),
                    "drone follow target jumped kind=SameBody droneMoveM=1",
                })
                    Assert.True(forbidden.Any(p => Regex.IsMatch(bad, p)), "nothing forbids " + bad);
            }
        }
    }
}
