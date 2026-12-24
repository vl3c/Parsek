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
            GhostMapPresence.StoreOverlapCopy(RecIdx, cycle, vessel);
            Store<Dictionary<uint, string>>("vesselPidToRecordingId")[vessel.persistentId] = RecId;
            if (shift.HasValue)
                Shifts[vessel.persistentId] = shift.Value;
            return vessel.persistentId;
        }

        // A 600 s arc flown in physics: points above the air and no orbit segment, so every copy's map
        // vessel is a state-vector one (no shift, no bounds).
        private static Recording PointsOnlyHop()
        {
            var points = new List<TrajectoryPoint>();
            for (double t = 100.0; t <= 700.0; t += 10.0)
                points.Add(new TrajectoryPoint
                {
                    ut = t, bodyName = "Kerbin", longitude = (t - 100.0) * 0.01, altitude = 100000.0,
                    velocity = new UnityEngine.Vector3(1500f, 0f, 0f),
                    rotation = new UnityEngine.Quaternion(0f, 0f, 0f, 1f)
                });
            return new Recording { RecordingId = RecId, VesselName = "Hop", Points = points };
        }

        private static Recording LoopingHop()
        {
            Recording rec = PointsOnlyHop();
            rec.LoopPlayback = true;
            rec.LoopTimeUnit = LoopTimeUnit.Sec;
            rec.LoopIntervalSeconds = Cadence;
            rec.TerminalStateValue = TerminalState.Landed;
            return rec;
        }

        private static Vessel WithOrbitDriver(Vessel vessel)
        {
            OrbitDriver driver = StateVectorOrbitUpdateCharacterizationTests.Alive(
                (OrbitDriver)FormatterServices.GetUninitializedObject(typeof(OrbitDriver)));
            driver.orbit = new Orbit();
            vessel.orbitDriver = driver;
            return vessel;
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
        public void RunFrame_EveryCopyGivesTheSeamCensusItsOwnLegAndSeam()
        {
            // Todo FLYBY-SEAM-CENSUS-MISSES-JUMPS: on the head's clock the copies read
            // skip.body-mismatch or skip.reaimed-seam-instant-unknown on a mission that is not re-aimed.
            RunCopies(1060.0, 5, 9);
            List<OrbitSegment> legs = FlyBy().OrbitSegments;
            var seams = new List<string>();
            for (long cycle = 5; cycle <= 9; cycle++)
            {
                uint pid = PidBase + (uint)cycle;
                Assert.True(ShadowRenderDriver.TryGetFreshStockConicSeed(pid, frame, out OrbitSegment seed, out _));
                Assert.True(ShadowRenderDriver.TryGetFreshStockConicSeedLoopUnit(
                    pid, frame, out GhostPlaybackLogic.LoopUnit unit));
                Assert.False(unit.IsReaim);
                int covering = MapRenderProbe.FindCoveringOrbitSegmentIndex(legs, OwnUT(1060.0, cycle));
                Assert.Equal(legs[covering].bodyName, seed.bodyName);
                Assert.Equal(MapRenderProbe.SeamSeedKindFaithful,
                    MapRenderProbe.ResolveSeamSeedKind(seed, legs[covering], legs, unit.IsReaim));
                int next = MapRenderProbe.FindCrossBodySuccessorIndex(legs, covering, seed.bodyName);
                seams.Add(next < 0 ? "none" : seed.bodyName + ">" + legs[next].bodyName);
            }
            Assert.Equal(new[] { "none", "none", "Sun>Dres", "Sun>Dres", "Kerbin>Sun" }, seams);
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
            WithOrbitDriver(Copies[(RecIdx, 7L)]);
            var bounds = Store<Dictionary<uint, (double startUT, double endUT)>>("ghostOrbitBounds");
            bounds[pid] = (SunAt + 700.0, DresAt + 700.0);

            // Live 1160: cycle 7 is at 460, ten seconds into Dres's sphere. The apply stops headless
            // in OrbitDriver.updateFromParameters (no Planetarium), after the bounds are stored.
            int spawned = GhostPlayback.MaxSpawnsPerFrame;
            Record.Exception(() => GhostMapPresence.EnsureOverlapInstances(
                RecIdx, rec, 1160.0, RecordingStore.CommittedRecordings, OverlappingUnit(), ref spawned));

            Assert.Equal((DresAt + 700.0, End + 700.0), bounds[pid]);
        }

        [UnityEntryFact]
        public void Sweep_ASegmentTheResolverDeclines_IsAskedAboutOnce()
        {
            GhostMapPresence.FindBodyByNameForTesting = name =>
                StateVectorOrbitUpdateCharacterizationTests.Alive(
                    TestBodyRegistry.CreateBody(name, 138000.0, 2.1e10));
            var rec = FlyBy();
            rec.PlaybackEnabled = false; // the resolver declines every segment
            RecordingStore.AddCommittedInternal(rec);
            uint pid = AddCopy(7, 700.0);
            WithOrbitDriver(Copies[(RecIdx, 7L)]);
            var bounds = Store<Dictionary<uint, (double startUT, double endUT)>>("ghostOrbitBounds");
            bounds[pid] = (Launch + 700.0, SunAt + 700.0);

            void Sweep(double liveUT)
            {
                int spawned = GhostPlayback.MaxSpawnsPerFrame;
                Record.Exception(() => GhostMapPresence.EnsureOverlapInstances(
                    RecIdx, rec, liveUT, RecordingStore.CommittedRecordings, OverlappingUnit(), ref spawned));
            }
            int Declines() => logLines.FindAll(l => l.Contains("[GhostMap]")
                && l.Contains("Overlap copy keeps its orbit") && l.Contains("cycle=7 ")).Count;

            for (double t = 1000.0; t < 1010.0; t += 1.0) // on the Sun segment
                Sweep(t);
            Assert.Equal(1, Declines());
            Sweep(1160.0); // on the Dres segment
            Sweep(1161.0);
            Assert.Equal(2, Declines());

            rec.PlaybackEnabled = true; // same segment, an answer that can differ
            Sweep(1162.0);
            Assert.Equal((DresAt + 700.0, End + 700.0), bounds[pid]);
            Assert.Equal(2, Declines());
        }

        // ------------------------------------------------------------------ one schedule per frame

        [Fact]
        public void CopySampleUT_NoShift_ResolvesTheScheduleOncePerFrame()
        {
            Recording rec = LoopingHop();
            RecordingStore.AddCommittedInternal(rec);
            uint pid = AddCopy(7, null);
            GhostPlaybackLogic.LoopUnitSet none = GhostPlaybackLogic.LoopUnitSet.Empty;
            double At(GhostPlaybackLogic.LoopUnitSet units)
            {
                Assert.True(GhostMapPresence.TryResolveOverlapCopySampleUT(pid, 1060.0, units, out double ut));
                return ut;
            }

            Assert.Equal(360.0, At(none), 6);
            rec.LoopIntervalSeconds = 120.0; // launch 7 now leaves at 940
            Assert.Equal(360.0, At(none), 6); // this frame's answer
            frame++;
            Assert.Equal(220.0, At(none), 6);

            // Another recording at the index (a same-id replace raises no index shift) is another question.
            Recording replacement = LoopingHop();
            RecordingStore.ResetForTesting();
            RecordingStore.AddCommittedInternal(replacement); // a launch every 100 s again
            Assert.Equal(360.0, At(none), 6);
            rec = replacement;
            frame++;

            // So are another loop-unit set and a shifted list.
            rec.LoopIntervalSeconds = 120.0;
            Assert.Equal(220.0, At(none), 6);
            rec.LoopIntervalSeconds = Cadence;
            Assert.Equal(360.0, At(OverlappingUnitOf(new[] { 1 })), 6);
            rec.LoopIntervalSeconds = 120.0;
            GhostMapPresence.ReindexPresenceAfterInsert(5);
            Assert.Equal(220.0, At(none), 6);
        }

        private static GhostPlaybackLogic.LoopUnitSet OverlappingUnitOf(int[] members)
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                members[0], members, Launch, End, cadenceSeconds: End - Launch,
                phaseAnchorUT: Launch, overlapCadenceSeconds: Cadence);
            var owner = new Dictionary<int, int>();
            foreach (int m in members) owner[m] = members[0];
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { members[0], unit } }, owner);
        }

        // ------------------------------------------------------------------ pid -> copy

        // The lookup answers exactly what a walk of the vessel map answers, for every pid ever stored.
        private static void AssertPidIndexAgrees(int expectedCopies)
        {
            var byPid = Store<Dictionary<uint, (int, long)>>("overlapCopyByPid");
            Assert.Equal(expectedCopies, Copies.Count);
            Assert.Equal(Copies.Count, byPid.Count);
            for (uint pid = PidBase; pid < PidBase + 20; pid++)
            {
                bool walked = false;
                (int, long) key = (-1, 0L);
                foreach (var kv in Copies)
                    if (kv.Value != null && kv.Value.persistentId == pid) { walked = true; key = kv.Key; }
                Assert.Equal(walked, GhostMapPresence.TryGetOverlapCycleForPid(pid, out int idx, out long cycle));
                Assert.Equal(key, (idx, cycle));
                Assert.Equal(walked, GhostMapPresence.IsOverlapInstanceVesselPid(pid));
            }
        }

        [UnityEntryFact]
        public void PidIndex_AgreesWithTheVesselMap_AfterEveryKindOfWrite()
        {
            AddCopy(5, 500.0); AddCopy(6, 600.0); AddCopy(7, null);
            Vessel other = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            other.persistentId = PidBase + 15;
            StateVectorOrbitUpdateCharacterizationTests.Alive(other);
            GhostMapPresence.StoreOverlapCopy(3, 5, other);
            AssertPidIndexAgrees(4);

            // Removal.
            GhostMapPresence.RemoveOverlapInstance(RecIdx, 5, "test");
            AssertPidIndexAgrees(3);

            // Re-point to a newer cycle: same vessel, another key.
            Vessel moved = Copies[(RecIdx, 6L)];
            GhostMapPresence.DropOverlapCopy(RecIdx, 6);
            GhostMapPresence.StoreOverlapCopy(RecIdx, 11, moved);
            AssertPidIndexAgrees(3);
            Assert.True(GhostMapPresence.TryGetOverlapCycleForPid(PidBase + 6, out _, out long cycle));
            Assert.Equal(11L, cycle);

            // A slot taken over by another vessel forgets the old one.
            GhostMapPresence.StoreOverlapCopy(3, 5, WithPid(PidBase + 16));
            AssertPidIndexAgrees(3);

            // The committed list grows and shrinks: indices move, and a removed entry's copies go.
            GhostMapPresence.ReindexPresenceAfterInsert(2);
            Assert.True(Copies.ContainsKey((4, 5L)));
            AssertPidIndexAgrees(3);
            AssertPidsFindTheirRecording();
            GhostMapPresence.ReindexPresenceAfterDelete(1);
            Assert.True(Copies.ContainsKey((3, 5L)));
            AssertPidIndexAgrees(3);
            AssertPidsFindTheirRecording();
            GhostMapPresence.ReindexPresenceAfterDelete(3);
            AssertPidIndexAgrees(2);
            AssertPidsFindTheirRecording();

            GhostMapPresence.RemoveAllGhostVessels("test", sceneTeardown: true);
            AssertPidIndexAgrees(0);
            AddCopy(8, 800.0);
            GhostMapPresence.ResetForTesting();
            AssertPidIndexAgrees(0);
            AddCopy(8, 800.0);
            GhostMapPresence.ResetBetweenTestRuns("test");
            AssertPidIndexAgrees(0);
        }

        // The map spine, the ghost menu and the focus read a pid's recording through this lookup, so a
        // copy that loses its entry when the committed list shifts is no longer driven at all.
        private static void AssertPidsFindTheirRecording()
        {
            Assert.NotEmpty(Copies);
            foreach (var kv in Copies)
                Assert.Equal(kv.Key.Item1, GhostMapPresence.FindRecordingIndexByVesselPid(kv.Value.persistentId));
        }

        private static Vessel WithPid(uint pid)
        {
            var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            vessel.persistentId = pid;
            return StateVectorOrbitUpdateCharacterizationTests.Alive(vessel);
        }

        [Fact]
        public void PidIndex_OnlyItsOwnFileWritesTheVesselMap_SourceGate()
        {
            string dir = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost"));
            var write = new Regex(@"overlap(InstanceVessels|CopyByPid)(\.(Add|Remove|Clear)\(|\[[^\]]*\] ?= )");
            int own = 0;
            foreach (string path in Directory.GetFiles(dir, "GhostMapPresence*.cs"))
            {
                string name = Path.GetFileName(path);
                int writes = write.Matches(Source("Ghost", name)).Count;
                if (name == "GhostMapPresence.OverlapCopyIndex.cs") own = writes;
                else Assert.True(writes == 0, name + " writes the overlap copy maps itself");
            }
            Assert.True(own >= 6);
        }

        // ------------------------------------------------------------------ a marker off the line

        // The owner's rule: an icon for every launch in flight, never none. The stock icon of a copy on
        // a traced leg is hidden, and the shared line is drawn only where the recording's one head is.
        private void AssertCopyIsMarkedAtItsOwnPlace(
            Recording rec, uint pid, double liveUT, double ownUT, GhostPlaybackLogic.LoopUnitSet units)
        {
            int cachedStateVector = -1;
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.StateVector,
                GhostMapPresence.ResolveMapPresenceGhostSource(
                    rec, false, false, ownUT, true, null, ref cachedStateVector, out _, out _, out _,
                    recordingIndex: RecIdx, loopMemberInWindow: true));

            var scene = new FakeScene { UT = liveUT, Units = units };
            scene.Ghosts[pid] = rec;
            ShadowRenderDriver.RunFrame(scene);
            Assert.True(ShadowRenderDriver.TryGetLastIntent(pid, out GhostRenderIntent intent));
            Assert.Equal(ownUT, intent.DriveUT, 6);
            Assert.True(ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, frame)); // its stock icon is off

            double head = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                RecIdx, rec.StartUT, rec.EndUT, liveUT, units, out bool hidden);
            Assert.True(hidden || !GhostTrajectoryPolylineRenderer.ShouldDrawLegAtHeadUT(100.0, 700.0, head),
                "the shared line is drawn, so this is not the case under test");

            // The place both scenes resolve for the copy: its own recorded point.
            var resolver = new GhostMapPlacementResolver("GhostMap", "Map marker", "overlap-test-", null,
                name => StateVectorOrbitUpdateCharacterizationTests.Alive(
                    TestBodyRegistry.CreateBody(name, 600000.0, 3.5316e12)));
            int cached = -1;
            bool placed = ParsekFlightMapMarkers.TryResolveOverlapInstanceHead(
                resolver, RecordingStore.CommittedRecordings, RecIdx, ownUT, liveUT, units,
                new LoopTurnBackBodiesCache(), ref cached,
                out GhostMapPlacementResolver.GhostMapPlacement placement, GhostPlaybackLogic.PrimaryCopyCycle);
            Assert.True(placed, "refused: " + placement.Refusal);
            Assert.Equal((ownUT - 100.0) * 0.01, placement.Sampled.longitude, 6);

            Assert.Equal(GhostTrajectoryPolylineRenderer.OverlapCopyMarkerPlace.RecordedPose,
                GhostTrajectoryPolylineRenderer.DecideOverlapCopyMarkerPlace(
                    rodeLine: false, placed, lineSkippedAFrame: false,
                    mayMarkOffLine: GhostMapPresence.MayMarkOverlapCopyOffLine(
                        rec, RecIdx, pid, null, RecordingStore.CommittedRecordings, units)));
        }

        [UnityEntryFact]
        public void StandaloneLoop_HeadPastTheEnd_PointsOnlyCopyIsMarkedAtItsOwnPlace()
        {
            // Live 1060: launch 7 is at 360. The recording is in no unit, so its one head is past the end.
            Recording rec = LoopingHop();
            RecordingStore.AddCommittedInternal(rec);
            AssertCopyIsMarkedAtItsOwnPlace(
                rec, AddCopy(7, null), 1060.0, 360.0, GhostPlaybackLogic.LoopUnitSet.Empty);
        }

        [UnityEntryFact]
        public void MissionLoop_HeadInAnotherMember_PointsOnlyCopyIsMarkedAtItsOwnPlace()
        {
            // The hop, then a coast in a second recording; a launch every 200 s. Live 1160: the head is
            // in the coast, launch 4 (at 900) is still on the hop at 360.
            Recording rec = PointsOnlyHop();
            RecordingStore.AddCommittedInternal(rec);
            RecordingStore.AddCommittedInternal(new Recording
            {
                RecordingId = "coast", ExplicitStartUT = 700.0, ExplicitEndUT = 1300.0,
                OrbitSegments = new List<OrbitSegment> { Seg(700.0, 1300.0, "Kerbin", 800000.0) }
            });
            var unit = new GhostPlaybackLogic.LoopUnit(
                RecIdx, new[] { 0, 1 }, 100.0, 1300.0, cadenceSeconds: 1200.0,
                phaseAnchorUT: 100.0, overlapCadenceSeconds: 200.0);
            var units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                new Dictionary<int, int> { { 0, 0 }, { 1, 0 } });
            AssertCopyIsMarkedAtItsOwnPlace(rec, AddCopy(4, null), 1160.0, 360.0, units);
        }

        [Theory]
        [InlineData(true, true, false, true, "OnLine")]         // the line carries it
        [InlineData(true, false, false, false, "OnLine")]
        [InlineData(false, true, false, true, "RecordedPose")]  // the line is elsewhere
        [InlineData(false, true, true, true, "None")]           // the line missed a frame: no jump off it
        [InlineData(false, false, false, true, "None")]         // no recorded place
        [InlineData(false, true, false, false, "None")]         // hidden on purpose
        public void MarkerPlace_OnTheLineWhenDrawn_AtTheRecordedPlaceWhenNot(
            bool rode, bool placed, bool skippedAFrame, bool may, string expected)
        {
            Assert.Equal(expected, GhostTrajectoryPolylineRenderer.DecideOverlapCopyMarkerPlace(
                rode, placed, skippedAFrame, may).ToString());
        }

        [Fact]
        public void LegDrawnRecently_CountsFramesOfTheLegHoldingTheCopy()
        {
            try
            {
                GhostTrajectoryPolylineRenderer.SetLegForTesting(RecId, 200.0, 300.0, true, 492);
                Assert.True(GhostTrajectoryPolylineRenderer.WasLegDrawnRecently(RecId, 250.0, 500));
                Assert.False(GhostTrajectoryPolylineRenderer.WasLegDrawnRecently(RecId, 250.0, 501));
                Assert.False(GhostTrajectoryPolylineRenderer.WasLegDrawnRecently(RecId, 350.0, 500));
                Assert.False(GhostTrajectoryPolylineRenderer.WasLegDrawnRecently("other", 250.0, 500));
                GhostTrajectoryPolylineRenderer.SetLegForTesting(RecId, 200.0, 300.0, true, 0);
                Assert.False(GhostTrajectoryPolylineRenderer.WasLegDrawnRecently(RecId, 250.0, 3));
            }
            finally
            {
                GhostTrajectoryPolylineRenderer.Clear();
            }
        }

        [Fact]
        public void MayMarkOffLine_ACopyWithNoVessel_StaysUnmarkedWhereItIsHiddenOnPurpose()
        {
            Recording rec = LoopingHop();
            RecordingStore.AddCommittedInternal(rec);
            GhostPlaybackLogic.LoopUnitSet none = GhostPlaybackLogic.LoopUnitSet.Empty;
            bool May(uint pid, HashSet<string> suppressed = null, float warp = 1f) =>
                GhostMapPresence.MayMarkOverlapCopyOffLine(
                    rec, RecIdx, pid, suppressed, RecordingStore.CommittedRecordings, none, warp);
            var hidden = new HashSet<string> { RecId };

            Assert.True(May(0));            // a climb: no orbit, so no vessel
            Assert.False(May(0, hidden));
            Assert.True(May(7, hidden));    // its vessel is there with the icon off

            // A sweep that spans a launch period above the ghost-hide warp keeps one icon.
            GhostMapPresence.RunOverlapPerInstanceSweep(1000.0, null, none);
            GhostMapPresence.RunOverlapPerInstanceSweep(1000.0 + Cadence, null, none);
            Assert.False(May(0, warp: 1000f));
            Assert.True(May(7, warp: 1000f));
            Assert.True(May(0, warp: 1f));
            GhostMapPresence.RunOverlapPerInstanceSweep(1001.0 + Cadence, null, none);
            Assert.True(May(0, warp: 1000f));

            rec.PlaybackEnabled = false;
            Assert.False(May(0));
            Assert.False(May(7));
        }

        [Theory]
        [InlineData("ParsekFlightMapMarkers.cs", "private bool DrawOneOverlapInstanceMarker(")]
        [InlineData("ParsekTrackingStation.cs", "private bool DrawOneTsOverlapInstanceMarker(")]
        public void Marker_BothScenesPlaceACopyByTheSharedRule_AfterTheIconCheck_SourceGate(
            string file, string method)
        {
            string source = Source("Controllers", file);
            int start = source.IndexOf(method, StringComparison.Ordinal);
            Assert.True(start >= 0);
            string body = source.Substring(start, source.IndexOf("return true; }", start, StringComparison.Ordinal) - start);

            // A visible stock icon returns first, so a copy never has both.
            int iconCheck = body.IndexOf(
                "if (instancePid != 0 && !GhostMapPresence.ShouldDrawNonProtoMarkerForGhost(instancePid)) { return false; }",
                StringComparison.Ordinal);
            int place = body.IndexOf("GhostTrajectoryPolylineRenderer.PlaceOverlapCopyMarker(", StringComparison.Ordinal);
            Assert.True(iconCheck >= 0 && place > iconCheck);
            Assert.Contains("GhostMapPresence.MayMarkOverlapCopyOffLine(", body);
            Assert.DoesNotContain("TryAnchorMarkerToPolyline(", body);
            // The Tracking Station camera on a clicked copy goes where that copy is drawn, line or not.
            if (method.Contains("Ts"))
                Assert.Contains("FollowDrawnMarker(markerKey, markerPos);", body);
        }

        // ------------------------------------------------------------------ the log FW-31 reads

        [Fact]
        public void LocateLine_NamesTheCopyAndTheHeadsClock_OnlyForACopy()
        {
            RunCopies(1060.0, 7, 7);

            Assert.Contains(logLines, l => l.Contains("[MapRender] shadow pid=" + (PidBase + 7) + " ")
                && l.EndsWith(" driveUT=360.000 body=Sun copyCycle=7 headUT=560.000"));
            Assert.Contains(logLines, l => l.Contains("[MapRender] shadow pid=" + HeadPid + " ")
                && l.EndsWith(" driveUT=560.000 body=Dres"));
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
        public void Wiring_CopiesUseTheirOwnWindow_AndEveryLiveCopyPathRefreshes_SourceGate()
        {
            string driver = Source("MapRender", "ShadowRenderDriver.cs");
            // A copy asks for its own cycle's re-aim window, never the primary's.
            Assert.Contains("overlapCopy && GhostMapPresence.TryGetOverlapCycleForPid(pid, out _, out long ownCycle) "
                + "? ownCycle : GhostPlaybackLogic.PrimaryCopyCycle", driver);
            Assert.Contains("idx, traj.RecordingId, recorded, currentUT, units, out long windowIndex, copyCycle)", driver);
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
