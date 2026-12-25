using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Parsek.Tests.Generators;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    // The pre-flight model of lane LCO-1: the injected low capture at Dres (LowCaptureOrbitFixture), looped.
    public partial class ReaimKeptFirstLegLaneSpecTests
    {
        private static GhostPlaybackLogic.LoopUnit LowCaptureUnit(
            MoonLaunchFixture.Chain chain, double switchOnUT, IBodyInfo bodies, out Recording rec, bool olderClock = false)
        {
            OptimizerRepeatPassSweepTests.Reset();
            RecordingBuilder b = LowCaptureOrbitFixture.BuildRecording(chain);
            rec = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(b.BuildV3Metadata(), rec);
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(b.BuildTrajectoryNode(), rec);
            var tree = new RecordingTree
            {
                Id = LowCaptureOrbitFixture.TreeId, TreeName = LowCaptureOrbitFixture.VesselName,
                RootRecordingId = rec.RecordingId, ActiveRecordingId = rec.RecordingId,
            };
            tree.AddOrReplaceRecording(rec);
            rec.TreeId = tree.Id;
            var mission = new Mission("m-low", tree.Id, LowCaptureOrbitFixture.VesselName)
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0,
                LoopAnchorUT = switchOnUT, LoopTrueWindowsFromUT = switchOnUT,
            };
            var trees = new List<RecordingTree> { tree };
            var committed = new List<Recording> { rec };
            GhostPlaybackLogic.LoopUnit unit;
            Assert.True(olderClock
                ? MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                    mission, trees, committed, 30.0, bodies, TransitedBodyRotationMode.Loose, false, out unit)
                : MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                    mission, trees, committed, 30.0, bodies, TransitedBodyRotationMode.Loose, false, out unit));
            Assert.True(unit.IsReaim);
            return unit;
        }

        // The ship never stands on the ground, so no sample may carry a ground clearance: the game draws one that does on
        // the terrain, 10 km under the burn (LCO-1's first flight), and nothing here has terrain to show it.
        [Fact]
        public void LowCapturePreset_NoSampleHasAGroundClearance()
        {
            var rec = new Recording();
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(
                LowCaptureOrbitFixture.BuildRecording(LowCaptureOrbitFixture.BuildChain()).BuildTrajectoryNode(), rec);
            List<TrajectoryPoint> samples = rec.Points
                .Concat(rec.TrackSections.Where(s => s.frames != null).SelectMany(s => s.frames)).ToList();
            Assert.Contains(samples, p => p.bodyName == "Dres" && p.altitude < 20000.0);
            Assert.All(samples, p => Assert.True(double.IsNaN(p.recordedGroundClearance), $"sample at {p.ut.ToString("R", IC)}"));
        }

        // A run started on the older clock keeps its early launch, so it waits beside Kerbin:
        // on Kerbin's leg, before the exit. A wait at the exit itself is drawn on the Sun leg, far off the ship's path.
        [Fact]
        public void LowCapture_OnTheOlderClock_WaitsOnKerbinsLeg_BeforeTheExit()
        {
            MoonLaunchFixture.Chain chain = LowCaptureOrbitFixture.BuildChain();
            using (LoopWorld stock = LoopWorld.StockAsTheGameReadsIt())
            {
                GhostPlaybackLogic.LoopUnit unit = LowCaptureUnit(chain, chain.EndUT + 2000.0, stock.Bodies, out _, olderClock: true);
                double exitUT = unit.ReaimPlan.Value.RecordedSoiExitUT;
                Assert.False(unit.ReaimPlan.Value.DepartureTurnEligible);
                Assert.True(unit.LaunchHoldEngaged);
                Assert.Equal(exitUT - OrbitDepartureTurn.LaunchHoldLeadSeconds, unit.RecordedSoiExitUT, 6);
            }
        }

        // Beside Kerbin and round the Sun on either side of Kerbin's edge (the flight starts in orbit, so it turns
        // where it stands), on both sides of Dres's edge, then beside the ship through the low capture burn and
        // through the burn that raises its low point 6.5 turns later; and the edge again on the next launch.
        [Fact]
        public void LCO1_StopsAtDresEdge_AndFliesBesideBothBurns()
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec("LCO-1-dres-low-capture-orbit-loop.toml");
            MoonLaunchFixture.Chain chain = LowCaptureOrbitFixture.BuildChain();
            using (LoopWorld stock = LoopWorld.StockAsTheGameReadsIt())
            {
                double jumpPast = Math.Ceiling(chain.EndUT / 1000.0) * 1000.0 + 1000.0;
                GhostPlaybackLogic.LoopUnit unit = LowCaptureUnit(chain, jumpPast + 30.0, stock.Bodies, out Recording rec);
                DepartureTurnLaneSyncTests.ForgetTheWindowsOfADroppedBuild(lines);
                // The loop is switched on while a window is open: the even step is over, the launch is not.
                Assert.True(unit.PhaseAnchorUT < jumpPast);
                Assert.True(unit.LaunchUTForCycle(0) > jumpPast + 1000.0);
                var jumps = new List<double>(); var untils = new List<double>();
                var onMap = new List<(double At, string Body, long Cycle)>();
                void Stop(long w, double recordedUT, double by, double until, string body)
                {
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, unit.LaunchUTForCycle(w) + 1.0, recordedUT, out double live));
                    double at = Math.Round(live - unit.PhaseAnchorUT);
                    jumps.Add(at + by); untils.Add(at + until);
                    if (body == null) return; // beside the ship, off the map
                    onMap.Add((at + by, body, w)); onMap.Add((at + until, body, w));
                }
                double edge = unit.ReaimPlan.Value.RecordedArrivalUT;
                double[] burns = chain.TargetArcs.Skip(1).Select(a => a.FromUT).ToArray(); // each arc starts at its burn's end
                Assert.Equal(2, burns.Length);
                double exit = unit.ReaimPlan.Value.RecordedSoiExitUT;
                for (long w = 0; w <= 1; w++)
                {
                    Stop(w, exit, -60.0, -48.0, "Kerbin");
                    Stop(w, exit, 60.0, 72.0, "Sun");
                    Stop(w, edge, -60.0, -48.0, "Sun");
                    Stop(w, edge, 180.0, 192.0, "Dres");
                    if (w != 0) continue;
                    foreach (double burn in burns)
                        Stop(w, burn, -100.0, 40.0, null);
                }
                output.WriteLine("anchor " + unit.PhaseAnchorUT.ToString("R", IC) + "\n" + string.Join("\n", jumps.Zip(untils, (a, b) => a.ToString("F0", IC) + " " + b.ToString("F0", IC))));
                Fly(unit, rec, n => stock[n], onMap);
                foreach (string l in lines.Where(l => l.Contains("seam-") || l.Contains(" window="))) output.WriteLine(l);
                Assert.Equal(jumps, Stops(spec, "TimeJump"));
                Assert.Equal(untils, Stops(spec, "WarpToUT"));
                Assert.Contains("{ cmd = \"TimeJump\", args = { ut = \"" + jumpPast.ToString("F0", IC) + "\" }", spec);
                Assert.Contains("injectedRecordings = \"low-capture-orbit\"", spec);
                Assert.Equal(2, Regex.Matches(spec, Regex.Escape("{ cmd = \"FarWatch\", args = { op = \"start\", tree = \"" + LowCaptureOrbitFixture.TreeId + "\", mode = \"follow\" }")).Count);
                Check(spec, 11,
                    "seam-crossing pid=1 recId=0a cycle=u1 from=Kerbin to=Sun verdict=jump ratio=1.0",
                    "departure turn declined: member=x",
                    "seam-crossing pid=1 recId=0a cycle=u1 from=Sun to=Dres verdict=jump ratio=1.0",
                    "seam-crossing pid=1 recId=0a cycle=u0 from=Sun to=Dres verdict=unmeasured ratio=",
                    "MissionLoopUnit: mission='x' orbit-arrival cut-at-target",
                    "landing turn not eligible reason=not-landing (Kerbin->Dres)",
                    "MissionLoopUnit: mission='x' target parking orbit cut by 160316.0s",
                    "drone follow target jumped kind=SameBody");
            }
        }
    }
}
