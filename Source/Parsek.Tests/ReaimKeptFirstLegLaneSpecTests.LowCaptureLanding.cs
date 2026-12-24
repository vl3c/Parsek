using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    // The pre-flight model of lane LCO-2: the injected low capture and landing at Dres (LowCaptureLandingFixture), looped.
    // How far the ship is off between frames beside it: ReaimTurnedArrivalBurnTests.LowCaptureLanding.cs.
    public partial class ReaimKeptFirstLegLaneSpecTests
    {
        internal const string LandingLane = "LCO-2-dres-low-capture-landing-loop.toml";

        /// <summary>The lane's jump past the recorded flight.</summary>
        internal static double LandingJumpPastUT(MoonLaunchFixture.Chain chain) => Math.Ceiling(chain.EndUT / 1000.0) * 1000.0 + 1000.0;

        /// <summary>The preset injected into its host save and read back as the game loads it: the tree, each row's files,
        /// then the optimizer pass of a load.</summary>
        internal static List<Recording> LoadLandingPreset(out RecordingTree tree)
        {
            string dir = Path.Combine(Path.GetTempPath(), "parsek-lco2-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.Copy(Path.Combine(FixtureCorpus.HarnessSavesRoot(), "pad-runway-pair", "persistent.sfs"), Path.Combine(dir, "persistent.sfs"));
                LowCaptureLandingFixture.Inject(dir, "persistent.sfs");
                tree = RecordingTree.Load(FixtureCorpus.ScenarioNode(dir).GetNodes("RECORDING_TREE").Single());
                foreach (Recording r in tree.Recordings.Values)
                {
                    string at = Path.Combine(dir, "Parsek", "Recordings", r.RecordingId);
                    Assert.True(RecordingSidecarStore.LoadRecordingFilesFromPathsForTesting(r, at + ".prec", at + "_vessel.craft", at + "_ghost.craft"));
                    Assert.NotNull(r.GhostVisualSnapshot);
                    Assert.Null(r.VesselSnapshot);
                }
            }
            finally { Directory.Delete(dir, true); }
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording r in tree.Recordings.Values) RecordingStore.AddRecordingWithTreeForTesting(r);
            List<string> saved = tree.Recordings.Keys.ToList();
            CommittedListOptimizer.RunOptimizationPass();
            List<Recording> rows = RecordingStore.CommittedRecordings.ToList();
            Assert.Equal(saved, rows.Select(r => r.RecordingId));
            return rows.OrderBy(r => r.StartUT).ToList();
        }

        internal static GhostPlaybackLogic.LoopUnit LandingUnit(RecordingTree tree, List<Recording> rows, double switchOnUT)
        {
            CommittedListOptimizer.PopulateLoopSyncParentIndices(rows);
            var mission = new Mission("m-low", tree.Id, LowCaptureLandingFixture.VesselName)
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0,
                LoopAnchorUT = switchOnUT, LoopTrueWindowsFromUT = switchOnUT,
            };
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, new List<RecordingTree> { tree }, rows, 30.0,
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(gameYears: true), TransitedBodyRotationMode.Loose, false,
                out GhostPlaybackLogic.LoopUnit unit));
            Assert.True(unit.IsReaim);
            return unit;
        }

        internal struct LaneStop
        {
            internal double Jump;                 // seconds after the anchor of the TimeJump
            internal double[] Until, Rates;       // of the WarpToUT steps after it
            internal string Body;                 // on the map; null: beside the ship
            internal long Cycle;
        }

        /// <summary>The lane's stops: on both launches 60 s before and 60 s after Kerbin's edge, 60 s before and 180 s after
        /// Dres's; beside the ship through the capture burn, the deorbit burn and from 60 s before the top of the descent to
        /// 7,000 m over its place, and at the top of the descent of the second launch.</summary>
        internal static List<LaneStop> LandingStops(GhostPlaybackLogic.LoopUnit unit, MoonLaunchFixture.Chain chain)
        {
            var stops = new List<LaneStop>();
            void Stop(long w, double recordedUT, double by, string body, double[] until, double[] rates = null)
            {
                Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, unit.LaunchUTForCycle(w) + 1.0, recordedUT, out double live));
                double at = Math.Round(live - unit.PhaseAnchorUT);
                stops.Add(new LaneStop { Jump = at + by, Until = until.Select(u => at + u).ToArray(), Rates = rates ?? new[] { 1.0 }, Body = body, Cycle = w });
            }
            ReaimMissionPlan plan = unit.ReaimPlan.Value;
            double capture = chain.TargetArcs[1].FromUT, deorbit = chain.TargetArcs[2].FromUT, top = chain.BrakesFromUT;
            for (long w = 0; w <= 1; w++)
            {
                Stop(w, plan.RecordedSoiExitUT, -60.0, "Kerbin", new[] { -48.0 });
                Stop(w, plan.RecordedSoiExitUT, 60.0, "Sun", new[] { 72.0 });
                Stop(w, plan.RecordedArrivalUT, -60.0, "Sun", new[] { -48.0 });
                Stop(w, plan.RecordedArrivalUT, 180.0, "Dres", new[] { 192.0 });
                if (w == 0)
                {
                    Stop(w, capture, -100.0, null, new[] { 40.0 });
                    Stop(w, deorbit, -100.0, null, new[] { 40.0 });
                    Stop(w, top, -60.0, null, new[] { 20.0, Math.Floor(LowCaptureLandingFixture.ClearOfTheGroundUT(chain) - top) }, new[] { 1.0, 10.0 });
                }
                else
                    Stop(w, top, -60.0, null, new[] { 20.0 });
            }
            return stops;
        }

        /// <summary>The real commit cuts the flight into four rows, with the capture burn and the parking orbit in the first,
        /// and a load keeps them as they are with the same ids in every run.</summary>
        [Fact]
        public void LowCaptureLandingPreset_IsCommittedInFourRows_TheCaptureBurnWithItsParkingOrbit()
        {
            MoonLaunchFixture.Chain chain = LowCaptureLandingFixture.BuildChain();
            List<Recording> rows = LoadLandingPreset(out RecordingTree tree);
            foreach (Recording r in rows)
                output.WriteLine(string.Format(IC, "{0} {1:F1}..{2:F1} {3} end={4} rules={5}", r.RecordingId, r.StartUT, r.EndUT,
                    string.Join(" ", r.TrackSections.Select(s => s.environment)), r.TerminalStateValue, r.SplitRuleVersion));
            Assert.Equal(4, rows.Count);
            Assert.All(rows, r => Assert.Equal(SplitRuleV4.Version, r.SplitRuleVersion));
            Assert.Equal(LowCaptureLandingFixture.RecordingId, rows[0].RecordingId);
            Assert.Equal(LowCaptureLandingFixture.TreeId, tree.Id);
            double capture = chain.TargetArcs[1].FromUT, deorbit = chain.TargetArcs[2].FromUT;
            Assert.Contains(rows[0].TrackSections, s => s.environment == SegmentEnvironment.Approach && s.startUT < capture && s.endUT > capture && s.endUT - s.startUT < 120.0);
            Assert.True(rows[0].EndUT > deorbit - 60.0);
            Assert.Equal(new[] { SegmentEnvironment.Approach }, rows[2].TrackSections.Select(s => s.environment).Distinct());
            Assert.Equal(chain.BrakesFromUT, rows[2].StartUT, 3);
            Assert.Equal(TerminalState.Landed, rows[3].TerminalStateValue);

            RecordingTree again = LowCaptureLandingFixture.Commit(chain);
            Assert.Equal(tree.Recordings.Keys.OrderBy(k => k, StringComparer.Ordinal), again.Recordings.Keys.OrderBy(k => k, StringComparer.Ordinal));
        }

        // A sample with a ground clearance is drawn on the terrain (LCO-1's first flight stood on the ground in both burns).
        [Fact]
        public void LowCaptureLandingPreset_StandsOnTheGroundOnlyAtItsEnd_AndComesDownEvenly()
        {
            MoonLaunchFixture.Chain chain = LowCaptureLandingFixture.BuildChain();
            List<Recording> rows = LoadLandingPreset(out _);
            double down = chain.EndUT - 30.0;
            foreach (TrajectoryPoint p in rows.SelectMany(r => r.Points.Concat(r.TrackSections.Where(s => s.frames != null).SelectMany(s => s.frames))))
            {
                if (p.recordedGroundClearance == 0.0) Assert.True(p.ut >= down - 1e-6, "clearance at " + p.ut.ToString("R", IC));
                else Assert.True(double.IsNaN(p.recordedGroundClearance) && p.ut <= down + 1e-6, "none at " + p.ut.ToString("R", IC));
                if (p.bodyName == "Dres") Assert.True(((Vector3d)p.velocity).magnitude > 1.0, "no speed at " + p.ut.ToString("R", IC));
            }
            Assert.All(rows[3].Points, p => Assert.Equal(0.0, p.recordedGroundClearance));

            // From the orbit's speed to the slow drop with no kick: under 1.5 g all the way, always downwards, and over one
            // place from 8,000 m on. The watch ends over Dres's highest ground.
            Vector3d At(double ut)
            {
                TrajectoryPoint p = MoonLaunchFixture.OverTheGround(chain, ut);
                double la = p.latitude * Math.PI / 180.0, lo = p.longitude * Math.PI / 180.0, r = 138000.0 + p.altitude;
                return new Vector3d(r * Math.Cos(la) * Math.Cos(lo), r * Math.Cos(la) * Math.Sin(lo), r * Math.Sin(la));
            }
            double most = 0.0, top = chain.BrakesFromUT;
            for (double ut = top - 10.0; ut < down - 1.0; ut += 1.0)
            {
                most = Math.Max(most, (At(ut + 1.0) - At(ut) * 2.0 + At(ut - 1.0)).magnitude);
                Assert.True(At(ut + 1.0).magnitude < At(ut).magnitude, "climbs at " + ut.ToString("R", IC));
            }
            output.WriteLine("most acceleration " + most.ToString("F1", IC) + " m/s2, speed at the top "
                + (At(top + 0.5) - At(top - 0.5)).magnitude.ToString("F0", IC) + " m/s over the ground");
            Assert.InRange(most, 1.0, 15.0);
            TrajectoryPoint clear = MoonLaunchFixture.OverTheGround(chain, LowCaptureLandingFixture.ClearOfTheGroundUT(chain)),
                stands = MoonLaunchFixture.OverTheGround(chain, down);
            Assert.Equal(LowCaptureLandingFixture.ClearOfTheGroundAltitude, clear.altitude, 3);
            Assert.Equal(0.0, stands.altitude, 3);
            Assert.Equal(stands.latitude, clear.latitude, 9);
            Assert.Equal(stands.longitude, clear.longitude, 9);
        }

        // Both sides of Kerbin's edge and of Dres's on two launches, and beside the ship through both burns and the descent.
        [Fact]
        public void LCO2_StopsAtTheEdges_TheBurns_AndTheDescent_AndItsPatternsReadTheCodesOwnLines()
        {
            MoonLaunchFixture.Chain chain = LowCaptureLandingFixture.BuildChain();
            using (var stock = new StockReaimBodies())
            {
                List<Recording> rows = LoadLandingPreset(out RecordingTree tree);
                double jumpPast = LandingJumpPastUT(chain);
                lines.Clear();
                GhostPlaybackLogic.LoopUnit unit = LandingUnit(tree, rows, jumpPast + 30.0);
                Assert.True(unit.PhaseAnchorUT > jumpPast + 1000.0);
                Assert.Equal(new[] { 0, 1, 2, 3 }, unit.MemberIndices.OrderBy(i => i));
                List<LaneStop> stops = LandingStops(unit, chain);
                output.WriteLine("jumpPast " + jumpPast.ToString("F0", IC) + " anchor " + unit.PhaseAnchorUT.ToString("R", IC) + " cadence " + unit.CadenceSeconds.ToString("R", IC));
                foreach (LaneStop s in stops)
                    output.WriteLine(s.Jump.ToString("F0", IC) + " -> " + string.Join(" ", s.Until.Select((u, i) => u.ToString("F0", IC) + "@" + s.Rates[i].ToString("F0", IC))) + " w" + s.Cycle + " " + (s.Body ?? "beside the ship"));
                Fly(unit, rows[0], stock, stops.Where(s => s.Body != null).SelectMany(s => new[] { (s.Jump, s.Body, s.Cycle), (s.Until[0], s.Body, s.Cycle) }));
                foreach (string l in lines.Where(l => l.Contains("seam-") || l.Contains("[Reaim]") || l.Contains("[ReaimPlayback]"))) output.WriteLine(l);

                string spec = DepartureTurnLaneSyncTests.ReadSpec(LandingLane);
                Assert.Equal(stops.Select(s => s.Jump), Stops(spec, "TimeJump"));
                Assert.Equal(stops.SelectMany(s => s.Until.Zip(s.Rates, (u, r) => (u, r))), Regex.Matches(spec,
                        "(?m)^  \\{ cmd = \"WarpToUT\", args = \\{ ut = \"\\$\\{mc\\.phaseAnchorUt\\+(\\d+)\\}\", maxRate = \"(\\d+)\"")
                    .Cast<Match>().Select(m => (double.Parse(m.Groups[1].Value, IC), double.Parse(m.Groups[2].Value, IC))));
                Assert.Contains("{ cmd = \"TimeJump\", args = { ut = \"" + jumpPast.ToString("F0", IC) + "\" }", spec);
                Assert.Contains("injectedRecordings = \"low-capture-landing\"", spec);
                Assert.Contains("count = { min = 4, max = 4 }", spec);
                Assert.Equal(stops.Count(s => s.Body == null), Regex.Matches(spec, Regex.Escape("{ cmd = \"FarWatch\", args = { op = \"start\", tree = \""
                    + LowCaptureLandingFixture.TreeId + "\", mode = \"follow\" }")).Count);
                const string id = LowCaptureLandingFixture.RecordingId;
                Check(spec, 13,
                    "seam-crossing pid=1 recId=x cycle=u1 from=Kerbin to=Sun verdict=jump ratio=1.0",
                    "seam-crossing pid=1 recId=x cycle=u1 from=Sun to=Dres verdict=jump ratio=1.0",
                    "seam-crossing pid=1 recId=x cycle=u0 from=Sun to=Dres verdict=unmeasured ratio=",
                    LandingAim.FormatLine(id, 0, LandingWay.WaitAtEdge, -63.516, 213483.1, 1.0, 2.0, null),
                    LandingAim.FormatLine(id, 1, LandingWay.JumpsAtEdge, 84.753, 0.0, 1.0, 2.0, "not-inbound"),
                    "departure turn declined: member=x",
                    // The code before the fix, and what it still says where the landing cannot be served.
                    "MissionLoopUnit: mission='x' ARRIVAL HOLD dest=Dres kind=rotation keepRevs=1/6 cutLen=160316s Talign=34800s",
                    "MissionLoopUnit: mission='x' destination loiter re-timed for the first part over the ground of Dres before its cut at=20895583 reason=no-room: today's look",
                    "MissionLoopUnit: mission='x' target parking orbit cut by 160316.0s: recorded samples before it drawn as before (clock-set-before-cut)",
                    FarWatchTransitions.FormatFollowTargetJumpLine("SameBody", 2833000.0, 2833000.0, 2833000.0, "Dres", 1, 1, 2),
                    FarWatchTransitions.FormatGhostDeviationLine(41234.5, 400, 2, id));

                // The lines only a running game writes, in the code's own wording.
                var game = new[]
                {
                    "missionconfig applied: mission='" + LowCaptureLandingFixture.VesselName + "' tree=" + LowCaptureLandingFixture.TreeId
                        + " loop=True intervalSeconds=0 anchorUt=" + jumpPast.ToString("R", IC) + " unitBuilt=True phaseAnchorUt=" + unit.PhaseAnchorUT.ToString("R", IC),
                    "startloopplayback initiated: mission='x'", "FastForwardToEventUT: jumping to UT=" + unit.PhaseAnchorUT.ToString("F1", IC),
                    "[Parsek][INFO][FarWatch] follow body=Dres recordingBody=Dres match=True rec=#0 mainBody=Dres source=Recording",
                    "[Parsek][INFO][FarWatch] follow body=Dres recordingBody=Dres match=True rec=#2 mainBody=Dres source=Recording",
                    "[Parsek][INFO][FarWatch] " + FarWatchTransitions.FormatGhostDeviationLine(25.6, 400, 2, id),
                };
                // One deviation line for each watch.
                string log = string.Join("\r\n", game.Concat(Enumerable.Repeat(game.Last(), stops.Count(s => s.Body == null) - 1)));
                foreach (string p in DepartureTurnLaneSyncTests.Patterns(spec, "required").Where(p => FlightOnly.Any(p.StartsWith)))
                    Assert.True(Regex.IsMatch(log, p), "no line for " + p);
                foreach (string p in DepartureTurnLaneSyncTests.Patterns(spec, "forbidden"))
                    Assert.False(game.Any(l => Regex.IsMatch(l, p)), "a good run writes " + p);
            }
        }
    }
}
