using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// QUICKLOAD-LEAVES-A-BURST-OPEN: an F5 while a kerbal's pack (or an RCS block) fires saves the
    /// start with no stop; after the F9 nothing fires, so the resumed recorder starts with empty
    /// thrust sets and no poll ever wrote the stop. The promotion now closes every jetpack / RCS
    /// burst the recording left open that the live vessel is not firing, at the quickload cut
    /// (or, for a later resume, at the recording's own end, never across the gap).
    /// </summary>
    [Collection("Sequential")]
    public class QuickloadOpenBurstTests : System.IDisposable
    {
        private const uint KerbalPid = 723310870u;
        private const uint RcsPid = 100000u;
        private const double CutUT = 150.0;
        private readonly List<string> logLines = new List<string>();

        public QuickloadOpenBurstTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static PartEvent Ev(double ut, PartEventType type, uint pid, int midx = 0, float value = 0f)
        {
            return new PartEvent
            {
                ut = ut, partPersistentId = pid, eventType = type,
                partName = pid == KerbalPid ? "kerbalEVA" : "RCSBlock.v2",
                moduleIndex = midx, value = value
            };
        }

        private static List<PartEvent> Close(
            List<PartEvent> recorded, double stopUT,
            HashSet<ulong> liveRcs = null, HashSet<uint> liveJetpack = null)
        {
            var events = new List<PartEvent>();
            int emitted = PartStateSeeder.EmitOpenBurstStops(
                recorded, liveRcs, liveJetpack, events, stopUT, "Recorder");
            Assert.Equal(events.Count, emitted);
            return events;
        }

        [Fact]
        public void OpenJetpackBurst_ClosedAtTheCut()
        {
            var recorded = new List<PartEvent>
            {
                Ev(120, PartEventType.EvaJetpackDeployed, KerbalPid),
                Ev(130, PartEventType.EvaJetpackThrustStarted, KerbalPid),
            };
            PartEvent stop = Assert.Single(Close(recorded, CutUT));
            Assert.Equal(PartEventType.EvaJetpackThrustStopped, stop.eventType);
            Assert.Equal(CutUT, stop.ut);
            Assert.Equal(KerbalPid, stop.partPersistentId);
            Assert.Equal("kerbalEVA", stop.partName);
            Assert.Contains(logLines, l => l.Contains("[Recorder]") && l.Contains(
                "Seed event: EvaJetpackThrustStopped pid=723310870 midx=0 part='kerbalEVA' " +
                "openedUT=130.00 ut=150.00 (open burst closed at resume)"));
            Assert.Contains(logLines, l => l.Contains("[Recorder]")
                && l.Contains("Open burst reconcile: closed=1 stillFiring=0"));
        }

        [Fact]
        public void OpenJetpackBurst_PlumeEndsAtTheCut()
        {
            var recorded = new List<PartEvent>
            {
                Ev(120, PartEventType.EvaJetpackDeployed, KerbalPid),
                Ev(130, PartEventType.EvaJetpackThrustStarted, KerbalPid),
            };
            List<PartEvent> all = recorded.Concat(Close(recorded, CutUT)).ToList();
            var state = new GhostPlaybackState();
            foreach (PartEvent evt in FlightRecorder.StableSortPartEventsByUT(all))
                GhostPlaybackLogic.TryUpdateEvaFlags(state, evt.eventType, out _);
            Assert.False(GhostPlaybackLogic.ShouldEmitEvaJetpackPlume(
                state.evaJetpackDeployed, state.evaJetpackThrusting, state.evaRagdoll));
        }

        [Fact]
        public void OpenRcsBlock_ClosedAtTheCutPerModule()
        {
            var recorded = new List<PartEvent>
            {
                Ev(110, PartEventType.RCSActivated, RcsPid, midx: 0, value: 0.8f),
                Ev(112, PartEventType.RCSNozzles, RcsPid, midx: 0, value: 3f),
                Ev(115, PartEventType.RCSThrottle, RcsPid, midx: 0, value: 0.5f),
                Ev(111, PartEventType.RCSActivated, RcsPid, midx: 1, value: 0.4f),
                Ev(116, PartEventType.RCSStopped, RcsPid, midx: 1),
            };
            PartEvent stop = Assert.Single(Close(recorded, CutUT));
            Assert.Equal(PartEventType.RCSStopped, stop.eventType);
            Assert.Equal(CutUT, stop.ut);
            Assert.Equal(RcsPid, stop.partPersistentId);
            Assert.Equal(0, stop.moduleIndex);
        }

        [Fact]
        public void RcsThrottledToZero_IsNotOpen()
        {
            var recorded = new List<PartEvent>
            {
                Ev(110, PartEventType.RCSActivated, RcsPid, value: 0.8f),
                Ev(115, PartEventType.RCSThrottle, RcsPid, value: 0f),
            };
            Assert.Empty(Close(recorded, CutUT));
        }

        [Fact]
        public void ClosedPairs_Untouched()
        {
            var recorded = new List<PartEvent>
            {
                Ev(130, PartEventType.EvaJetpackThrustStarted, KerbalPid),
                Ev(131, PartEventType.EvaJetpackThrustStopped, KerbalPid),
                Ev(110, PartEventType.RCSActivated, RcsPid, value: 0.8f),
                Ev(114, PartEventType.RCSStopped, RcsPid),
            };
            Assert.Empty(Close(recorded, CutUT));
            Assert.DoesNotContain(logLines, l => l.Contains("Open burst reconcile:"));
        }

        [Fact]
        public void NothingRecorded_EmitsNothing()
        {
            Assert.Empty(Close(new List<PartEvent>(), CutUT));
            Assert.Empty(Close(null, CutUT));
        }

        [Fact]
        public void EnginesAndLightsLeftOpen_AreNotClosed()
        {
            // A save carries engine, light and robotic state, so they run on past the load.
            var recorded = new List<PartEvent>
            {
                Ev(110, PartEventType.EngineIgnited, RcsPid, value: 1f),
                Ev(111, PartEventType.LightOn, RcsPid),
                Ev(112, PartEventType.RoboticMotionStarted, RcsPid),
            };
            Assert.Empty(Close(recorded, CutUT));
        }

        [Fact]
        public void LiveFiringRcs_KeepsItsBurst()
        {
            var recorded = new List<PartEvent>
            {
                Ev(110, PartEventType.RCSActivated, RcsPid, midx: 2, value: 0.8f),
            };
            var live = new HashSet<ulong> { FlightRecorder.EncodeEngineKey(RcsPid, 2) };
            Assert.Empty(Close(recorded, CutUT, liveRcs: live));
            Assert.Contains(logLines, l => l.Contains("Open burst reconcile: closed=0 stillFiring=1"));
        }

        [Fact]
        public void StartExactlyAtTheCut_SurvivesTheTrimAndClosesThere()
        {
            var rec = new Recording { RecordingId = "rec-cut" };
            rec.Points.Add(new TrajectoryPoint { ut = 100 });
            rec.Points.Add(new TrajectoryPoint { ut = CutUT });
            rec.Points.Add(new TrajectoryPoint { ut = 170 });
            rec.PartEvents.Add(Ev(CutUT, PartEventType.EvaJetpackThrustStarted, KerbalPid));
            rec.PartEvents.Add(Ev(165, PartEventType.EvaJetpackThrustStopped, KerbalPid));

            ParsekScenario.TrimRecordingPastUT(rec, CutUT);
            Assert.Single(rec.PartEvents);

            double stopUT = PartStateSeeder.ResolveOpenBurstStopUT(CutUT, rec.EndUT, CutUT);
            PartEvent stop = Assert.Single(Close(rec.PartEvents, stopUT));
            Assert.Equal(PartEventType.EvaJetpackThrustStopped, stop.eventType);
            Assert.Equal(CutUT, stop.ut);
        }

        [Fact]
        public void StopNeverPrecedesItsStart()
        {
            var recorded = new List<PartEvent>
            {
                Ev(140, PartEventType.EvaJetpackThrustStarted, KerbalPid),
            };
            PartEvent stop = Assert.Single(Close(recorded, 120.0));
            Assert.Equal(140.0, stop.ut);
        }

        [Fact]
        public void ResolveStopUT_QuickloadCutWins()
        {
            Assert.Equal(CutUT, PartStateSeeder.ResolveOpenBurstStopUT(CutUT, 149.2, 150.0));
        }

        [Fact]
        public void ResolveStopUT_LaterResume_StopsAtTheRecordingEndNotAcrossTheGap()
        {
            Assert.Equal(200.0, PartStateSeeder.ResolveOpenBurstStopUT(double.NaN, 200.0, 900.0));
        }

        [Fact]
        public void ResolveStopUT_NoCutAndEndNotBeforeNow_IsNow()
        {
            Assert.Equal(900.0, PartStateSeeder.ResolveOpenBurstStopUT(double.NaN, 900.0, 900.0));
            Assert.Equal(900.0, PartStateSeeder.ResolveOpenBurstStopUT(double.NaN, double.NaN, 900.0));
        }
    }
}
