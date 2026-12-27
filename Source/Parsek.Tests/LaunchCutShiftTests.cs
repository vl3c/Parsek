using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security;
using Xunit;
using LoopCut = Parsek.GhostPlaybackLogic.LoopCut;

namespace Parsek.Tests
{
    /// <summary>
    /// The launch-side loiter cut's body-fixed shift (todo REAIM-CUT-PARKING-BURN-OFF-ORBIT): a re-aimed
    /// loop that skips whole revolutions of its parking orbit at the launch planet drew the burn after it
    /// where the planet had turned to, hundreds to thousands of km off the orbit the burn leaves.
    /// </summary>
    [Collection("Sequential")]
    public class LaunchCutShiftTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public LaunchCutShiftTests() => Reset();

        public void Dispose()
        {
            Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private void Reset()
        {
            GhostPlaybackLogic.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = logLines.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
        }

        private static LoopCut Cut(double start, double length) => new LoopCut { StartUT = start, LengthSeconds = length };

        // Span [0, 1000], a cut of 200 s from 100, another of 50 s from 400, the exit at 600, and one
        // past the exit.
        private static GhostPlaybackLogic.LoopUnit Unit(double shiftEndUT = 600.0)
            => new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, 0, 1000, 1000, 5000, 1000, null, null, null, null,
                loiterCuts: new[] { Cut(100, 200), Cut(400, 50), Cut(700, 90) }, launchCutShiftEndUT: shiftEndUT);

        [Theory]
        [InlineData(50.0, 0.0)]     // the climb stays on its pad
        [InlineData(299.0, 0.0)]    // inside the cut: never drawn
        [InlineData(300.0, -200.0)] // the cut's end, where the loop resumes
        [InlineData(420.0, -200.0)]
        [InlineData(450.0, -250.0)]
        [InlineData(599.9, -250.0)]
        [InlineData(600.0, 0.0)]    // the exit: the destination has its own rules
        [InlineData(900.0, 0.0)]
        public void TheShift_IsMinusTheTimeCutBefore_UntilTheExit(double loopUT, double expected)
        {
            Assert.Equal(expected, GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(Unit(), loopUT, 0));
            Assert.Equal(0.0, GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(Unit(double.NaN), loopUT, 0));
        }

        // It is the M4b knob's own formula on the launch side: live time since the launch minus the
        // recorded time since the span start.
        [Fact]
        public void TheShift_IsTheKnobsFormula_AndTheMapMarkersReadTheSameValue()
        {
            GhostPlaybackLogic.LoopUnit unit = Unit();
            var units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } }, new Dictionary<int, int> { { 0, 0 } });
            foreach (double phase in new[] { 20.0, 99.0, 120.0, 180.0, 205.0, 300.0 })
            {
                double live = 5000.0 + 1000.0 + phase;
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double loopUT, out long cycle));
                Assert.Equal(1, cycle);
                double shift = GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(unit, loopUT, 0);
                Assert.Equal(GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(live, 6000.0, loopUT, 0.0), shift, 6);
                Assert.Equal(shift, GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(0, live, loopUT, units));
            }
            Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(3, 6300.0, 500.0, units));
        }

        private static Recording Flown(string id, params (SegmentEnvironment env, double from, double to)[] sections)
        {
            var r = new Recording { RecordingId = id };
            foreach ((SegmentEnvironment env, double from, double to) in sections)
                r.TrackSections.Add(new TrackSection { environment = env, startUT = from, endUT = to });
            return r;
        }

        [Fact]
        public void TheUnitDecision_NamesWhyItDeclines()
        {
            var cuts = new[] { Cut(100, 200), Cut(700, 90) };
            Recording ship = Flown("ship", (SegmentEnvironment.Atmospheric, 0, 80), (SegmentEnvironment.ExoBallistic, 80, 900));
            Recording landed = Flown("minmus-stop", (SegmentEnvironment.SurfaceStationary, 350, 500));
            double Decide(IReadOnlyList<LoopCut> c, Recording other, out double removed, out string why)
                => GhostPlaybackLogic.DecideLaunchCutShiftEndUT(
                    c, 600.0, new[] { ship, other }, new[] { 0, 1 }, out removed, out why);

            // The climb before the cut is no reason; a cut past the exit is not counted.
            Assert.Equal(600.0, Decide(cuts, null, out double cut, out string reason));
            Assert.Equal(200.0, cut);
            Assert.Null(reason);

            Assert.True(double.IsNaN(Decide(null, null, out cut, out reason)));
            Assert.Equal("no-launch-cut", reason);
            Assert.True(double.IsNaN(Decide(new[] { Cut(700, 90) }, null, out cut, out reason)));
            Assert.Equal("no-launch-cut", reason);
            Assert.Equal(0.0, cut);

            // A landing between the parking orbit and the exit stays on its recorded ground.
            Assert.True(double.IsNaN(Decide(cuts, landed, out cut, out reason)));
            Assert.Equal("surface-after-cut rec=minmus-stop env=SurfaceStationary at=350", reason);
            // Past the exit it does not count, and neither does a dropped stage's own fall.
            Assert.Equal(600.0, Decide(cuts, Flown("later", (SegmentEnvironment.SurfaceMobile, 650, 800)), out _, out _));
            landed.IsDebris = true;
            Assert.Equal(600.0, Decide(cuts, landed, out _, out _));
        }

        // Every committed mission that cuts its parking orbit, unturned, loop 1: where the loop resumes,
        // the recorded burn meets its orbits as it did in the recording. Without the shift it is far off.
        [Theory]
        [InlineData("dres-orbit-recorded", 2700)]
        [InlineData("duna-one-recorded", 1000)]
        [InlineData("eeloo-orbit-recorded", 250)]
        [InlineData("eve-orbit-recorded", 200)]
        [InlineData("eve3-landing-stock", 1000)]
        [InlineData("jool-orbit-recorded", 2700)]
        [InlineData("moho-orbit-recorded", 1200)]
        public void TheBurnAfterACutParkingOrbit_MeetsItsOrbit(string fixture, double missedByKm)
        {
            ReaimLaunchPieceTests.Built b = Assert.Single(ReaimLaunchPieceTests.BuildAll(fixture));
            Assert.Equal(b.Plan.RecordedSoiExitUT, b.Unit.LaunchCutShiftEndUT);
            Assert.Contains(logLines, l => l.Contains("[INFO][Reaim]") && l.Contains("launch parking orbit cut by ")
                && l.Contains("shifted to stay on their orbit until soiExit="));
            double cutEnd = b.Unit.LoiterCuts[0].EndUT;
            double worst = 0.0;
            int handOffs = 0;
            foreach (int m in b.Unit.MemberIndices)
            {
                Recording rec = b.Committed[m];
                List<TrajectoryPoint> samples = ReaimLaunchPieceTests.BodyFixedSamples(rec);
                foreach (OrbitSegment conic in rec.OrbitSegments.Where(s => s.bodyName == "Kerbin" && s.endUT > cutEnd))
                    foreach (TrajectoryPoint pt in samples.Where(p => p.ut >= conic.endUT - 1e-6 && p.ut < conic.endUT + 5.0
                        && p.ut < b.Plan.RecordedSoiExitUT).Take(1))
                    {
                        double live = ReaimLaunchPieceTests.LiveAt(b.Unit, 1, 0.0, pt.ut);
                        double shift = GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(b.Unit, pt.ut, 0);
                        double Gap(double seconds, double clockUT) => (ReaimLaunchPieceTests.Over(conic, pt.ut, clockUT)
                            - GhostCoastAttitudePlan.BodyLocalPosition(pt.latitude,
                                pt.longitude - 360.0 * seconds / ReaimLaunchPieceTests.Day, pt.altitude, 600000.0)).magnitude;
                        double recorded = Gap(0.0, pt.ut);
                        Assert.InRange(Gap(shift, live), recorded - 1.0, recorded + 1.0);
                        worst = Math.Max(worst, Gap(0.0, live));
                        handOffs++;
                    }
            }
            Assert.True(handOffs > 0 && worst > missedByKm * 1000.0,
                string.Format(CultureInfo.InvariantCulture, "{0} hand-offs, unshifted off by {1:F0} km", handOffs, worst / 1000.0));
        }

        [Fact]
        public void AMissionWithNoCutParkingOrbit_HasNoShift()
        {
            foreach (ReaimLaunchPieceTests.Built b in ReaimLaunchPieceTests.BuildAll("duna-direct-recorded"))
                Assert.True(double.IsNaN(b.Unit.LaunchCutShiftEndUT));
            Assert.DoesNotContain(logLines, l => l.Contains("launch parking orbit cut by"));
        }

        // The engine: the ship, the early second ghost and a stage dropped after the cut all carry it,
        // and a stage whose own frame is before the cut carries none.
        private static MockTrajectory Traj(string id, double start, double end)
        {
            var t = new MockTrajectory().WithTimeRange(start, end);
            t.RecordingId = id;
            return t;
        }

        [UnityEntryFact]
        public void TheEngine_StampsTheShipAndItsDroppedStage()
        {
            GhostPlaybackLogic.LoopUnit unit = Unit();
            var engine = new GhostPlaybackEngine(new UnitMemberPlaybackCharacterizationTests.InertPositioner(new List<string>()));
            engine.DestroyGhostResourcesOverrideForTesting = s => { };
            engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } }, new Dictionary<int, int> { { 0, 0 } }));
            MockTrajectory stage = Traj("stage", 0, 1000);
            stage.IsDebris = true;
            stage.LoopSyncParentIdx = 0;
            var trajs = new List<IPlaybackTrajectory> { Traj("ship", 0, 1000), stage };
            var flags = trajs.Select(t => new TrajectoryPlaybackFlags { recordingId = t.RecordingId, chainEndUT = 1000 }).ToArray();

            // Phase 50: the climb. Phase 200: recorded 400 + 50 = 450, past both cuts. Phase 420:
            // recorded 760 + ..., past the exit.
            foreach ((double phase, double expected) in new[] { (50.0, 0.0), (210.0, -250.0), (420.0, 0.0) })
            {
                for (int i = 0; i < 2; i++)
                {
                    engine.ghostStates[i] = new GhostPlaybackState { loopCycleIndex = 1, bodyFixedShiftSeconds = 7.0 };
                    try
                    {
                        // One index at a time: a headless host stops the frame at its first Unity call.
                        engine.UpdatePlayback(
                            trajs, flags.Select((f, k) => { f.skipGhost = k != i; return f; }).ToArray(),
                            new FrameContext { currentUT = 6000.0 + phase, warpRate = 1f, protectedIndex = -1, protectedLoopCycleIndex = -1 });
                    }
                    catch (Exception ex) when (ex is MissingMethodException || ex is SecurityException || ex is MethodAccessException)
                    {
                    }
                    Assert.True(engine.ghostStates.TryGetValue(i, out GhostPlaybackState state), "phase " + phase + " #" + i);
                    Assert.Equal(expected, state.bodyFixedShiftSeconds);
                    // The rule itself too: a read between two frames is at another recorded time.
                    Assert.Same(unit.LaunchCut, state.launchCut);
                }
            }
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][Engine]")
                && l.Contains("launch side after a cut parking orbit: #1 rec=stage cycle=1 bodyFixedShift=-250.0s"));
        }

        // The mirror at the target: minus nothing before the arrival, the time still to be cut up to each
        // cut, nothing after the last.
        [Theory]
        [InlineData(300.0, -200.0)] // the launch side is untouched
        [InlineData(600.0, 0.0)]    // between the two spheres
        [InlineData(649.9, 0.0)]
        [InlineData(650.0, 140.0)]  // the arrival
        [InlineData(700.0, 140.0)]  // the first cut's start, the last instant drawn before it
        [InlineData(790.0, 50.0)]   // its end, where the loop resumes
        [InlineData(900.0, 0.0)]
        [InlineData(double.NaN, 0.0)]
        public void TheShiftAtTheTarget_IsTheTimeStillToBeCut(double loopUT, double expected)
        {
            var cuts = new[] { Cut(100, 200), Cut(700, 90), Cut(850, 50) };
            ArrivalCutShift at = GhostPlaybackLogic.DecideArrivalCutShift(cuts, 650.0, "Duna", false, true,
                new[] { Flown("ship") }, new[] { 0 }, b => "Sun", out double removed, out string why);
            Assert.Null(why);
            Assert.Equal(140.0, removed);
            GhostPlaybackLogic.LoopUnit Built(double launchEnd, ArrivalCutShift shift) => new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, 0, 1000, 1000, 5000, 1000, null, null, null, null,
                loiterCuts: cuts, launchCutShiftEndUT: launchEnd, arrivalCutShift: shift);
            GhostPlaybackLogic.LoopUnit unit = Built(600.0, at);
            Assert.Equal(expected, GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(unit, loopUT, 0));
            Assert.Equal(loopUT >= 650.0 ? expected : 0.0,
                GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(Built(double.NaN, at), loopUT, 0));
            LaunchCutClock turned = LaunchCutClock.WithArrivalTurn(unit.LaunchCut, null);
            Assert.Equal(expected, turned.ShiftAt(loopUT));
            Assert.Null(Built(double.NaN, null).LaunchCut);
        }

        [Fact]
        public void TheDecisionAtTheTarget_NamesWhyItDeclines()
        {
            var cuts = new[] { Cut(100, 200), Cut(700, 90) };
            TrackSection On(string body, SegmentEnvironment env, double from, double to) => new TrackSection
            { environment = env, startUT = from, endUT = to, frames = new List<TrajectoryPoint> { new TrajectoryPoint { ut = from, bodyName = body } } };
            Recording With(params TrackSection[] sections)
            {
                var r = new Recording { RecordingId = "x" };
                r.TrackSections.AddRange(sections);
                return r;
            }
            Recording ship = With(On("Kerbin", SegmentEnvironment.Atmospheric, 0, 80), On("Duna", SegmentEnvironment.ExoPropulsive, 660, 690),
                On("Duna", SegmentEnvironment.Atmospheric, 900, 1000));
            string Why(Recording other, out ArrivalCutShift shift, IReadOnlyList<LoopCut> c = null, bool trigger = false, bool holds = true, double clockSetFor = double.NaN)
            {
                shift = GhostPlaybackLogic.DecideArrivalCutShift(c ?? cuts, 650.0, "Duna", trigger, holds,
                    new[] { ship, other }, new[] { 0, 1 }, b => b == "Ike" ? "Duna" : "Sun", out _, out string why, clockSetFor);
                Assert.Equal(why == null, shift != null);
                return why;
            }
            Assert.Null(Why(null, out ArrivalCutShift at));
            Assert.True(at.Covers(0));
            Assert.Equal("no-cut-at-target", Why(null, out _, new[] { Cut(100, 200) }));
            Assert.Equal("descent-trigger", Why(null, out _, trigger: true));
            Assert.Equal("no-rotation-hold", Why(null, out _, holds: false));
            foreach (SegmentEnvironment env in new[] { SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary, SegmentEnvironment.Approach })
                foreach (string body in new[] { "Duna", "Ike" })
                    Assert.Equal(env == SegmentEnvironment.Approach && body == "Duna" ? null : "ground-before-cut rec=x env=" + env + " at=660",
                        Why(With(On(body, env, 660, 680)), out _));
            // Low over a target with no air the ship goes with its orbit, unless it comes down there before the cut ends.
            foreach (TerminalState end in new[] { TerminalState.Destroyed, TerminalState.Landed })
                foreach (double until in new[] { 680.0, 800.0 })
                {
                    Recording falls = With(On("Duna", SegmentEnvironment.Approach, 660, until));
                    falls.TerminalStateValue = end;
                    falls.ExplicitEndUT = until;
                    Assert.Equal(until > 790.0 ? null : "ground-before-cut rec=x env=Approach at=660", Why(falls, out _));
                }
            // A predicted crash that a later flight of the ship flew past did not come down.
            foreach (int version in new[] { SplitRuleV4.Version, 3 })
            {
                Recording passed = With(On("Duna", SegmentEnvironment.Approach, 660, 680));
                passed.TerminalStateValue = TerminalState.Destroyed;
                passed.TerminalPredicted = true;
                passed.ExplicitEndUT = 680.0;
                passed.SplitRuleVersion = version;
                passed.ChainId = "c";
                passed.ChainIndex = 0;
                var next = new Recording { RecordingId = "next", ChainId = "c", ChainIndex = 1 };
                GhostPlaybackLogic.DecideArrivalCutShift(cuts, 650.0, "Duna", false, true,
                    new[] { ship, passed, next }, new[] { 0, 1, 2 }, b => "Sun", out _, out string flownPast);
                Assert.Equal(version == 3 ? "ground-before-cut rec=x env=Approach at=660" : null, flownPast);
            }
            // The clock has to stand the planet right after the cut.
            Assert.Null(Why(null, out _, clockSetFor: 790.0));
            Assert.Equal("clock-set-before-cut at=670", Why(null, out _, clockSetFor: 670.0));
            // Before the arrival and after the cut the ground is where it should be.
            Assert.Null(Why(With(On("Duna", SegmentEnvironment.SurfaceStationary, 600, 650), On("Duna", SegmentEnvironment.SurfaceStationary, 790, 800)), out _));
            // A ship at Kerbin, which the mission lifted off from, is left alone; one round the Sun or a moon is not.
            Assert.Null(Why(With(On("Kerbin", SegmentEnvironment.ExoBallistic, 600, 700)), out at));
            Assert.True(at.Covers(0) && !at.Covers(1));
            Assert.Null(Why(With(On("Sun", SegmentEnvironment.ExoBallistic, 600, 700), On("Ike", SegmentEnvironment.ExoBallistic, 700, 720)), out at));
            Assert.True(at.Covers(1));
        }

        // The engine stamps the ship before the cut at its target with the shift and says so once.
        [UnityEntryFact]
        public void TheEngine_StampsTheShipBeforeTheCutAtItsTarget()
        {
            var at = new ArrivalCutShift(650.0, new[] { 790.0 }, new[] { 90.0 }, new HashSet<int> { 1 });
            var unit = new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, 1 }, 0, 1000, 1000, 5000, 1000, null, null, null, null, loiterCuts: new[] { Cut(700, 90) }, arrivalCutShift: at);
            var engine = new GhostPlaybackEngine(new UnitMemberPlaybackCharacterizationTests.InertPositioner(new List<string>()));
            engine.DestroyGhostResourcesOverrideForTesting = s => { };
            engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } }, new Dictionary<int, int> { { 0, 0 }, { 1, 0 } }));
            var trajs = new List<IPlaybackTrajectory> { Traj("ship", 0, 1000), Traj("left", 0, 1000) };
            foreach ((int i, double phase, double expected) in new[] { (0, 660.0, 90.0), (1, 660.0, 0.0), (0, 720.0, 0.0) })
            {
                engine.ghostStates[i] = new GhostPlaybackState { loopCycleIndex = 1, bodyFixedShiftSeconds = 7.0 };
                GhostPlaybackState state = engine.ghostStates[i];
                bool active = false;
                try
                {
                    engine.UpdateUnitMemberPlaybackForTesting(i, trajs[i],
                        new TrajectoryPlaybackFlags { recordingId = trajs[i].RecordingId, chainEndUT = 1000 },
                        new FrameContext { currentUT = 6000.0 + phase, warpRate = 1f, protectedIndex = -1, protectedLoopCycleIndex = -1 },
                        trajs, false, true, true, ref state, ref active);
                }
                catch (Exception ex) when (ex is MissingMethodException || ex is SecurityException || ex is MethodAccessException)
                {
                }
                Assert.Equal(expected, engine.ghostStates[i].bodyFixedShiftSeconds);
                Assert.Same(unit.LaunchCut.ForIndex(i), engine.ghostStates[i].launchCut);
            }
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][Engine]")
                && l.Contains("target side before a cut parking orbit: #0 rec=ship cycle=1 bodyFixedShift=90.0s"));
        }

        // The early second ghost (copy N+1 climbing while N is still out) is at its own place on the
        // launch side: here past the cut while
        // the ship itself has left this recording.
        [UnityEntryFact]
        public void TheEngine_StampsTheEarlySecondGhost_WithItsOwnShift()
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, 1 }, 0, 1020, 1000, 300, 1020, null, null, null, null,
                loiterCuts: new[] { Cut(10, 20) }, launchBodyRotationPeriodSeconds: 700, launchHoldEngaged: true,
                recordedSoiExitUT: 600, launchCutShiftEndUT: 600);
            var engine = new GhostPlaybackEngine(new UnitMemberPlaybackCharacterizationTests.InertPositioner(new List<string>()));
            engine.DestroyGhostResourcesOverrideForTesting = s => { };
            engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } }, new Dictionary<int, int> { { 0, 0 }, { 1, 0 } }));
            var trajs = new List<IPlaybackTrajectory> { Traj("climb", 0, 500), Traj("cruise", 500, 1020) };
            var second = new GhostPlaybackState { loopCycleIndex = 2, isBoundaryOverlapSecondary = true };
            engine.ghostStates[0] = new GhostPlaybackState { loopCycleIndex = 1 };
            engine.overlapGhosts[0] = new List<GhostPlaybackState> { second };
            GhostPlaybackState ship = engine.ghostStates[0];
            bool active = false;
            try
            {
                engine.UpdateUnitMemberPlaybackForTesting(0, trajs[0],
                    new TrajectoryPlaybackFlags { recordingId = "climb", chainEndUT = 500 },
                    new FrameContext { currentUT = 2200, warpRate = 1f, protectedIndex = -1, protectedLoopCycleIndex = -1 },
                    trajs, false, true, true, ref ship, ref active);
            }
            catch (Exception ex) when (ex is MissingMethodException || ex is SecurityException || ex is MethodAccessException)
            {
            }
            Assert.Equal(-20.0, second.bodyFixedShiftSeconds);
            Assert.Same(unit.LaunchCut, second.launchCut);
            Assert.Equal(0.0, engine.ghostStates[0].bodyFixedShiftSeconds);
        }
    }
}
