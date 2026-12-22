using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Parsek.Display;
using Parsek.MapRender;
using Xunit;

namespace Parsek.Tests.MapRender
{
    /// <summary>
    /// Todo OVERLAP-COPIES-FOLLOW-ONE-ORBIT-ON-MAP: a mission that relaunches before the previous
    /// flight ends has one map vessel per live copy, and each copy is sampled at its own launch
    /// cycle's instant. Sampled at the recording's one span clock, every copy switched to the target
    /// planet's orbit in the frame the head did. Drives the real
    /// <see cref="ShadowRenderDriver.RunFrame"/> over a fake scene and fake map vessels.
    /// </summary>
    [Collection("Sequential")]
    public class OverlapCopySampleClockTests : IDisposable
    {
        private const int RecIdx = 0;
        private const string RecId = "overlap-flyby";
        private const uint PidBase = 9000u;
        private const uint HeadPid = 8000u;
        private const double Launch = 100.0, SunAt = 200.0, DresAt = 450.0, End = 600.0;
        private const double Cadence = 100.0;

        private readonly List<string> logLines = new List<string>();
        private int frame = 500;

        public OverlapCopySampleClockTests()
        {
            GhostMapPresence.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ShadowRenderDriver.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MapRenderTrace.FrameCounterOverrideForTesting = () => frame;
        }

        public void Dispose()
        {
            DrawnLegs.Clear();
            MapRenderTrace.FrameCounterOverrideForTesting = null;
            ShadowRenderDriver.Reset();
            GhostMapPresence.ResetForTesting();
            RecordingStore.ResetForTesting();
            GhostMapPresence.FindBodyByNameForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ fixtures

        private sealed class FakeScene : IGhostMapScene
        {
            internal readonly Dictionary<uint, IPlaybackTrajectory> Ghosts =
                new Dictionary<uint, IPlaybackTrajectory>();
            internal double UT;
            internal GhostPlaybackLogic.LoopUnitSet Units = GhostPlaybackLogic.LoopUnitSet.Empty;
            internal int Index = RecIdx;

            public bool IsActive => true;
            public double CurrentUT => UT;
            public GhostPlaybackLogic.LoopUnitSet LoopUnits => Units;
            public IReadOnlyCollection<uint> GhostPids => Ghosts.Keys;
            public bool TryResolveGhost(uint pid, out IPlaybackTrajectory t, out int idx)
            {
                idx = Index;
                return Ghosts.TryGetValue(pid, out t);
            }
            public GhostTrajectoryPolylineRenderer.BodySurfaceProvider BodySurface => null;
            public bool IsStarBody(string bodyName) => bodyName == "Sun";
            public CelestialBody ResolveBody(string bodyName) => null;
            public void DriveMapPresence(double currentUT) { }
        }

        private static OrbitSegment Seg(double start, double end, string body, double sma) =>
            new OrbitSegment
            {
                startUT = start, endUT = end, epoch = start, bodyName = body,
                semiMajorAxis = sma, eccentricity = 0.1
            };

        private static Recording FlyBy() => new Recording
        {
            RecordingId = RecId,
            VesselName = "Fly-by",
            ExplicitStartUT = Launch,
            ExplicitEndUT = End,
            OrbitSegments = new List<OrbitSegment>
            {
                Seg(Launch, SunAt, "Kerbin", 700000.0),
                Seg(SunAt, DresAt, "Sun", 27116736602.0),
                Seg(DresAt, End, "Dres", 300000.0),
            }
        };

        // Span 500 s, a launch every 100 s: five copies in flight, one span-clock head.
        private static GhostPlaybackLogic.LoopUnitSet OverlappingUnit()
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                RecIdx, new[] { RecIdx }, Launch, End, cadenceSeconds: End - Launch,
                phaseAnchorUT: Launch, overlapCadenceSeconds: Cadence);
            Assert.True(GhostPlaybackLogic.UnitMemberOverlaps(unit));
            return Units(unit);
        }

        private static GhostPlaybackLogic.LoopUnitSet Units(GhostPlaybackLogic.LoopUnit unit) =>
            new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { RecIdx, unit } },
                new Dictionary<int, int> { { RecIdx, RecIdx } });

        private static T Store<T>(string name, Type owner = null)
        {
            FieldInfo f = (owner ?? typeof(GhostMapPresence)).GetField(
                name, BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(f);
            return (T)f.GetValue(null);
        }

        private static Dictionary<(int, long), Vessel> Copies =>
            Store<Dictionary<(int, long), Vessel>>("overlapInstanceVessels");
        private static Dictionary<uint, double> Shifts =>
            Store<Dictionary<uint, double>>("ghostOrbitEpochShift");
        private static HashSet<string> DrawnLegs => Store<HashSet<string>>(
            "drewNonOrbitalLegRecordings", typeof(GhostTrajectoryPolylineRenderer));

        private static uint AddCopy(long cycle, double? shift)
        {
            var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            vessel.persistentId = PidBase + (uint)cycle;
            StateVectorOrbitUpdateCharacterizationTests.Alive(vessel);
            Copies[(RecIdx, cycle)] = vessel;
            Store<Dictionary<uint, string>>("vesselPidToRecordingId")[vessel.persistentId] = RecId;
            if (shift.HasValue)
                Shifts[vessel.persistentId] = shift.Value;
            return vessel.persistentId;
        }

        private static double OwnUT(double liveUT, long cycle) => liveUT - cycle * Cadence;

        // One frame with a map vessel per live copy, plus one plain ghost of the same recording.
        private FakeScene RunCopies(double liveUT, long first, long last, bool registerShift = true)
        {
            var rec = FlyBy();
            var scene = new FakeScene { UT = liveUT, Units = OverlappingUnit() };
            for (long c = first; c <= last; c++)
                scene.Ghosts[AddCopy(c, registerShift ? c * Cadence : (double?)null)] = rec;
            scene.Ghosts[HeadPid] = rec;
            ShadowRenderDriver.RunFrame(scene);
            return scene;
        }

        private static void AssertDrives(uint pid, double driveUT, string body)
        {
            Assert.True(ShadowRenderDriver.TryGetLastIntent(pid, out GhostRenderIntent intent));
            Assert.True(intent.Visible, "pid " + pid + " hidden");
            Assert.Equal(body, intent.FrameBodyName);
            Assert.Equal(driveUT, intent.DriveUT, 6);
            Assert.True(ShadowRenderDriver.TryGetFreshStockConicSeed(
                pid, 500, out OrbitSegment seg, out string seedBody));
            Assert.Equal(body, seedBody);
            Assert.InRange(driveUT, seg.startUT, seg.endUT);
        }

        // ------------------------------------------------------------------ the defect

        [Theory]
        [InlineData(true)]
        [InlineData(false)] // a state-vector copy registers no shift: its own schedule answers
        public void RunFrame_EachCopySitsAtItsOwnInstant_NotAtTheHeads(bool registerShift)
        {
            if (!registerShift)
                RecordingStore.AddCommittedInternal(FlyBy());

            // Live 1060: the head is at 560, past the Dres crossing at 450. The copy one launch
            // behind crossed 10 s ago, the next is still 90 s short of it.
            RunCopies(1060.0, 5, 9, registerShift);

            AssertDrives(PidBase + 5, OwnUT(1060.0, 5), "Dres"); // 560, where the head is
            AssertDrives(PidBase + 6, OwnUT(1060.0, 6), "Dres"); // 460
            AssertDrives(PidBase + 7, OwnUT(1060.0, 7), "Sun");  // 360
            AssertDrives(PidBase + 8, OwnUT(1060.0, 8), "Sun");  // 260
            AssertDrives(PidBase + 9, OwnUT(1060.0, 9), "Kerbin"); // 160
        }

        [Fact]
        public void RunFrame_CopiesAheadOfTheHead_KeepTheirOwnOrbit()
        {
            // Live 1120: the span clock has wrapped, so the head is the newest flight (120, Kerbin)
            // and every other copy is ahead of it.
            RunCopies(1120.0, 6, 10);

            AssertDrives(PidBase + 6, 520.0, "Dres");
            AssertDrives(PidBase + 7, 420.0, "Sun");
            AssertDrives(PidBase + 10, 120.0, "Kerbin");
        }

        [Fact]
        public void RunFrame_CopyOneLaunchBehind_CrossesTheSeamOneLaunchLater()
        {
            // The older copy crosses into Dres's sphere at live 950 (450 + 5 launches), the next at 1050.
            RunCopies(951.0, 5, 6);
            AssertDrives(PidBase + 5, 451.0, "Dres");
            AssertDrives(PidBase + 6, 351.0, "Sun");

            RunCopies(1049.0, 5, 6);
            AssertDrives(PidBase + 6, 449.0, "Sun");

            RunCopies(1051.0, 5, 6);
            AssertDrives(PidBase + 6, 451.0, "Dres");
        }

        [Fact]
        public void RunFrame_AGhostThatIsNoCopy_KeepsTheSpanClock()
        {
            FakeScene scene = RunCopies(1060.0, 5, 9);

            double head = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                RecIdx, Launch, End, 1060.0, scene.Units, out bool hidden);
            Assert.False(hidden);
            Assert.Equal(560.0, head, 6);
            AssertDrives(HeadPid, head, "Dres");
            Assert.Contains(logLines, l => l.Contains("[MapRender]")
                && l.Contains("ghosts=6") && l.Contains("overlapOwnClock=5 "));
        }

        [Fact]
        public void RunFrame_CopyWithNoResolvableClock_DrawsNothing_NeverTheHead()
        {
            // No shift, and the committed list no longer holds the recording.
            RunCopies(1060.0, 7, 7, registerShift: false);

            Assert.True(ShadowRenderDriver.TryGetLastIntent(PidBase + 7, out GhostRenderIntent intent));
            Assert.False(intent.Visible);
            Assert.False(ShadowRenderDriver.TryGetFreshStockConicSeed(PidBase + 7, frame, out _, out _));
        }

        [Fact]
        public void RunFrame_StandaloneLoopCopy_IsDrivenInsideItsRecording()
        {
            // A recording that loops on its own is in no unit, so the span clock answers with the
            // live UT: outside the recording, and the copy was not drawn by the spine at all.
            var scene = new FakeScene { UT = 1060.0 };
            uint pid = AddCopy(7, 700.0);
            scene.Ghosts[pid] = FlyBy();
            ShadowRenderDriver.RunFrame(scene);
            AssertDrives(pid, 360.0, "Sun");
        }

        // ------------------------------------------------------------------ the clock helper

        [Fact]
        public void CycleSampleUT_StandaloneLoop_FollowsItsOwnSchedule()
        {
            var rec = FlyBy();
            rec.Points = new List<TrajectoryPoint>
            {
                StateVectorOrbitUpdateCharacterizationTests.Pt(Launch),
                StateVectorOrbitUpdateCharacterizationTests.Pt(End)
            };
            rec.LoopPlayback = true;
            rec.LoopTimeUnit = LoopTimeUnit.Sec;
            rec.LoopIntervalSeconds = Cadence;
            var committed = new List<Recording> { rec };
            Assert.True(GhostMapPresence.ResolveOverlapSchedule(
                rec, RecIdx, committed, GhostPlaybackLogic.LoopUnitSet.Empty,
                out double playbackStart, out double scheduleStart, out _, out _, out double cycleDuration));

            double newer = GhostMapPresence.ResolveOverlapCycleSampleUT(
                rec, RecIdx, 3, false, scheduleStart + 3 * cycleDuration + 40.0, committed,
                GhostPlaybackLogic.LoopUnitSet.Empty);
            double older = GhostMapPresence.ResolveOverlapCycleSampleUT(
                rec, RecIdx, 2, false, scheduleStart + 3 * cycleDuration + 40.0, committed,
                GhostPlaybackLogic.LoopUnitSet.Empty);
            Assert.Equal(playbackStart + 40.0, newer, 6);
            Assert.Equal(newer + cycleDuration, older, 6);
        }

        [Fact]
        public void CycleSampleUT_BoundarySecondary_ReadsTheNextLaunchsClock()
        {
            // The zero-slack launch-hold loop of BoundaryOverlapClockTests: in the borrow window the
            // next launch flies beside the primary.
            var rec = new Recording { RecordingId = RecId, ExplicitStartUT = 0.0, ExplicitEndUT = 1000.0 };
            var unit = new GhostPlaybackLogic.LoopUnit(
                RecIdx, new[] { RecIdx }, 0, 1000, 1000, 300, 1000, null, null, null, null,
                loiterCuts: null, arrivalHoldSeconds: 0.0, arrivalHoldAtUT: double.NaN,
                arrivalAlignPeriodSeconds: double.NaN, arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: 700, launchHoldEngaged: true, recordedSoiExitUT: 600);
            GhostPlaybackLogic.LoopUnitSet units = Units(unit);
            var committed = new List<Recording> { rec };

            int found = 0;
            for (double t = 300.0; t < 6300.0; t += 10.0)
            {
                double primary = GhostPlaybackLogic.ResolveTrackingStationSampleFrame(
                    RecIdx, 0, 1000, t, units, out _, out bool has, out double secondary, out long cycle);
                if (!has) continue;
                found++;
                Assert.Equal(secondary, GhostMapPresence.ResolveOverlapCycleSampleUT(
                    rec, RecIdx, cycle, true, t, committed, units), 6);
                Assert.NotEqual(primary, secondary, 3);
                Assert.True(double.IsNaN(GhostMapPresence.ResolveOverlapCycleSampleUT(
                    rec, RecIdx, cycle + 1, true, t, committed, units)));
            }
            Assert.True(found > 0);
        }

        [Fact]
        public void CopySampleUT_PlainGhost_IsNotAnswered()
        {
            AddCopy(5, 500.0);
            Assert.False(GhostMapPresence.TryResolveOverlapCopySampleUT(
                HeadPid, 1060.0, OverlappingUnit(), out _));
        }

        // ------------------------------------------------------------------ the applied orbit

        [Theory]
        // Applied [200,450] shifted by 700, covering segment [450,600] or [200,450].
        [InlineData(true, 700, true, 360, 700, 200, 450, false)]  // still inside the applied segment
        [InlineData(true, 700, true, 451, 700, 450, 600, true)]   // flew into the next one
        [InlineData(true, 700, true, 150, 700, 100, 200, true)]   // before it (a clock moved back)
        [InlineData(true, 700, true, 520, 700, 200, 450, false)]  // a gap: nothing covers it
        [InlineData(true, 700, true, 360, 702, 200, 450, true)]   // the schedule moved
        [InlineData(true, 700, true, 360, 700.5, 200, 450, false)]
        [InlineData(false, 0, true, 360, 700, 200, 450, true)]    // a state-vector copy reached a segment
        [InlineData(true, 700, false, 360, 700, 200, 450, true)]
        public void ShouldReseed_OnlyWhenTheAppliedSegmentNoLongerServesTheCopy(
            bool hasShift, double storedShift, bool hasBounds, double effUT, double shift,
            double coverStart, double coverEnd, bool expected)
        {
            Assert.Equal(expected, GhostMapPresence.ShouldReseedOverlapCopy(
                hasShift, storedShift, hasBounds, 200 + 700, 450 + 700, effUT, shift,
                Seg(coverStart, coverEnd, "Sun", 1e9)));
        }

        [Fact]
        public void ShouldReseed_NoRecordedSegment_False() =>
            Assert.False(GhostMapPresence.ShouldReseedOverlapCopy(false, 0, false, 0, 0, 360, 700, null));

        [UnityEntryFact]
        public void Sweep_CopyPastItsFirstSegment_IsReseededOnTheNextOne()
        {
            GhostMapPresence.FindBodyByNameForTesting = name =>
                StateVectorOrbitUpdateCharacterizationTests.Alive(
                    TestBodyRegistry.CreateBody(name, 138000.0, 2.1e10));
            var rec = FlyBy();
            RecordingStore.AddCommittedInternal(rec);
            uint pid = AddCopy(7, 700.0);
            Vessel vessel = Copies[(RecIdx, 7L)];
            OrbitDriver driver = StateVectorOrbitUpdateCharacterizationTests.Alive(
                (OrbitDriver)FormatterServices.GetUninitializedObject(typeof(OrbitDriver)));
            driver.orbit = new Orbit();
            vessel.orbitDriver = driver;
            var bounds = Store<Dictionary<uint, (double startUT, double endUT)>>("ghostOrbitBounds");
            bounds[pid] = (SunAt + 700.0, DresAt + 700.0);

            // Live 1160: cycle 7 is at 460, ten seconds into Dres's sphere. The apply stops headless
            // in OrbitDriver.updateFromParameters (no Planetarium), after the bounds are stored.
            int spawned = GhostPlayback.MaxSpawnsPerFrame;
            Record.Exception(() => GhostMapPresence.EnsureOverlapInstances(
                RecIdx, rec, 1160.0, RecordingStore.CommittedRecordings, OverlappingUnit(), ref spawned));

            Assert.Equal((DresAt + 700.0, End + 700.0), bounds[pid]);
        }

        // ------------------------------------------------------------------ the drawn leg

        [Fact]
        public void DrawnLeg_HidesOnlyTheCopyThatIsOnATracedLeg()
        {
            uint coasting = AddCopy(5, 500.0);
            uint climbing = AddCopy(9, 900.0);
            Store<Dictionary<uint, string>>("vesselPidToRecordingId")[HeadPid] = RecId;
            ShadowRenderDriver.SetTracedPathIntentStampForTesting(climbing, frame);

            Assert.False(GhostMapPresence.IsPolylineOwningGhostPhase(climbing)); // no leg drawn
            DrawnLegs.Add(RecId);
            Assert.True(GhostMapPresence.IsPolylineOwningGhostPhase(climbing));
            Assert.False(GhostMapPresence.IsPolylineOwningGhostPhase(coasting));
            Assert.True(GhostMapPresence.IsPolylineOwningGhostPhase(HeadPid)); // one vessel per recording
        }

        // ------------------------------------------------------------------ wiring

        [Fact]
        public void Wiring_CopiesUseRecordedSegments_AndEveryLiveCopyPathRefreshes_SourceGate()
        {
            string driver = Source("MapRender", "ShadowRenderDriver.cs");
            // The re-aim window is the primary cycle's; a copy never takes it.
            Assert.Contains("overlapCopy ? recorded : GhostMapPresence.ResolveEffectiveMapOrbitSegments(", driver);
            Assert.Contains("ownClock ? ChainSampler.SampleAtOwnClock(chain, ownClockUT)", driver);

            const string call = "RefreshOverlapCopyOrbit(";
            string sweep = Source("Ghost", "GhostMapPresence.OverlapInstances.cs");
            Assert.Equal(2, Regex.Matches(sweep, Regex.Escape(call)).Count); // overlap copies + the secondary
            Assert.Single(Regex.Matches(
                Source("Ghost", "GhostMapPresence.OverlapHighWarp.cs"), Regex.Escape(call)));
        }

        private static string Source(string folder, string file)
        {
            string path = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", folder, file));
            return Regex.Replace(Regex.Replace(SourceTextCache.ReadAllText(path), @"//[^\n]*", ""), @"\s+", " ");
        }
    }
}
