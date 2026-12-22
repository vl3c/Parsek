using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Parsek.Display;
using Parsek.MapRender;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// One map vessel per launch of a mission that overlaps itself: each copy is drawn on the orbit
    /// its own launch is on (todo MAP-COPIES-ON-NEWEST-ORBIT), and the copies stay booked through a
    /// removed or inserted recording and hand the map camera on before they go (todo
    /// MAP-COPY-BOOKKEEPING).
    /// </summary>
    [Collection("Sequential")]
    public class OverlapCopyMapTests : IDisposable
    {
        private const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private const uint OlderPid = 801u, NewerPid = 802u;

        private readonly Harmony harmony = new Harmony("parsek.overlap-copy-map." + Guid.NewGuid().ToString("N"));
        private static readonly List<uint> CameraAskedFor = new List<uint>();
        private static readonly List<(uint pid, OrbitSegment segment, double shift)> Applied =
            new List<(uint pid, OrbitSegment segment, double shift)>();

        public OverlapCopyMapTests() => Reset();

        public void Dispose()
        {
            harmony.UnpatchAll(harmony.Id);
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            ShadowRenderDriver.Reset();
            CameraAskedFor.Clear();
            Applied.Clear();
            sourcesAsked = 0;
        }

        private static int sourcesAsked;

        public static void CountSourceAsk() => sourcesAsked++;

        private void Prefix(Type type, string method, string prefix)
        {
            MethodInfo target = type.GetMethod(method, S);
            Assert.NotNull(target);
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(OverlapCopyMapTests).GetMethod(prefix, S)));
        }

        public static bool FrameNine(ref int __result) { __result = 9; return false; }

        public static bool NoteCamera(Vessel dying) { CameraAskedFor.Add(dying.persistentId); return false; }

        public static bool NoteApply(Vessel vessel, OrbitSegment segment, double loopEpochShiftSeconds)
        {
            Applied.Add((vessel.persistentId, segment, loopEpochShiftSeconds));
            return false;
        }

        private static Dictionary<(int recIdx, long cycle), Vessel> Copies
            => (Dictionary<(int recIdx, long cycle), Vessel>)typeof(GhostMapPresence)
                .GetField("overlapInstanceVessels", S).GetValue(null);

        private static Dictionary<uint, int> IndexByPid
            => (Dictionary<uint, int>)typeof(GhostMapPresence)
                .GetField("vesselPidToRecordingIndex", S).GetValue(null);

        // The copy of one launch, booked as CreateOverlapInstanceVessel books it (SvGhost books the
        // vessel as the recording's one primary, which a copy is not).
        private static Vessel Copy(int recIdx, long cycle, uint pid)
        {
            Vessel copy = StateVectorOrbitUpdateCharacterizationTests.SvGhost(recIdx, pid);
            ((Dictionary<int, Vessel>)typeof(GhostMapPresence)
                .GetField("vesselsByRecordingIndex", S).GetValue(null)).Remove(recIdx);
            Copies[(recIdx, cycle)] = copy;
            IndexByPid[pid] = recIdx;
            return copy;
        }

        private static OrbitSegment Seg(double start, double end, double sma) => new OrbitSegment
        {
            bodyName = "Kerbin", startUT = start, endUT = end, epoch = start, semiMajorAxis = sma,
            eccentricity = 0.01,
        };

        // ---- bookkeeping ----------------------------------------------------------------------

        [UnityEntryFact]
        public void RemovedRecording_TakesItsCopiesWithIt()
        {
            Vessel copy = Copy(2, 7L, 5151u);

            GhostMapPresence.HandleCommittedRecordingRemoving(2);
            GhostMapPresence.ReindexPresenceAfterDelete(2);

            Assert.DoesNotContain(copy, Copies.Values);
            Assert.False(GhostMapPresence.IsGhostMapVessel(5151u),
                "the copy left the store without being removed: nothing can remove it any more");
        }

        [UnityEntryFact]
        public void InsertedOrRemovedRow_KeepsTheCopysRecordingIndex()
        {
            Copy(3, 7L, 6161u);

            GhostMapPresence.ReindexPresenceAfterInsert(1);
            Assert.Equal(4, GhostMapPresence.FindRecordingIndexByVesselPid(6161u));

            GhostMapPresence.ReindexPresenceAfterDelete(0);
            Assert.Equal(3, GhostMapPresence.FindRecordingIndexByVesselPid(6161u));
        }

        [UnityEntryFact]
        public void EndingCopy_HandsTheMapCameraOnFirst()
        {
            Prefix(typeof(GhostMapPresence), "RetargetPlanetariumCameraOffDyingGhost", nameof(NoteCamera));
            Copy(2, 7L, 5152u);

            GhostMapPresence.RemoveOverlapInstance(2, 7L, "cycle-ended");

            Assert.Empty(Copies);
            Assert.Equal(new[] { 5152u }, CameraAskedFor);
        }

        // ---- each copy on its own launch's orbit -----------------------------------------------

        private sealed class Scene : IGhostMapScene
        {
            public Recording Rec;
            public GhostPlaybackLogic.LoopUnitSet Units;
            public double Now;
            public bool IsActive => true;
            public double CurrentUT => Now;
            public GhostPlaybackLogic.LoopUnitSet LoopUnits => Units;
            public IReadOnlyCollection<uint> GhostPids { get; set; } = new List<uint> { OlderPid, NewerPid };
            public bool TryResolveGhost(uint pid, out IPlaybackTrajectory t, out int i) { t = Rec; i = 0; return true; }
            public GhostTrajectoryPolylineRenderer.BodySurfaceProvider BodySurface => null;
            public bool IsStarBody(string bodyName) => false;
            public CelestialBody ResolveBody(string bodyName) => null;
            public void DriveMapPresence(double currentUT) { }
        }

        [UnityEntryFact]
        public void DirectorSeedsEachCopyWithTheOrbitItsOwnLaunchIsOn()
        {
            Prefix(typeof(ShadowRenderDriver), "UnityFrame", nameof(FrameNine));
            // Recorded: 0..1000 on a 700 km orbit, 1000..2000 on a 900 km orbit. Launched every 1000 s
            // from 10000 on.
            var rec = new Recording { RecordingId = "r", VesselName = "V", ExplicitStartUT = 0, ExplicitEndUT = 2000 };
            rec.OrbitSegments.Add(Seg(0, 1000, 700000));
            rec.OrbitSegments.Add(Seg(1000, 2000, 900000));
            var unit = new GhostPlaybackLogic.LoopUnit(0, new[] { 0 }, 0, 2000, 2000, 10000, 1000);
            Copy(0, 0L, OlderPid);
            Copy(0, 1L, NewerPid);
            GhostMapPresence.ghostOrbitEpochShift[OlderPid] = 10000;
            GhostMapPresence.ghostOrbitEpochShift[NewerPid] = 11000;
            var scene = new Scene { Rec = rec, Units = DescentTriggerDirectPathHazardTests.UnitSet(unit) };

            // The first launch is 1500 s in, the second 500 s in.
            scene.Now = 11500;
            ShadowRenderDriver.RunFrame(scene);
            Assert.Equal(900000, SeedSma(OlderPid));
            Assert.Equal(700000, SeedSma(NewerPid));

            // 900 s in, the first launch's copy alone is back on the low orbit whatever the others do.
            scene.Now = 10900;
            ShadowRenderDriver.RunFrame(scene);
            Assert.Equal(700000, SeedSma(OlderPid));
        }

        private static double SeedSma(uint pid)
        {
            Assert.True(ShadowRenderDriver.TryGetFreshStockConicSeed(pid, 9, out OrbitSegment seed, out _), "no seed " + pid);
            return seed.semiMajorAxis;
        }

        [UnityEntryFact]
        public void CopyThatLeftItsOrbit_IsReseededOnItsNextOne_AtItsOwnLaunch()
        {
            Prefix(typeof(GhostMapPresence), "ApplyOrbitToVessel", nameof(NoteApply));
            // Recorded 10000..12000 on two orbits, looped every 1000 s: at 15500 launch 4 is 1500 s in
            // and launch 5 is 500 s in. Both copies still hold the orbit they were made on.
            var rec = new Recording
            {
                RecordingId = "r", VesselName = "V", LoopPlayback = true, LoopIntervalSeconds = 1000,
                LoopTimeUnit = LoopTimeUnit.Sec,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 10000, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 12000, bodyName = "Kerbin" });
            rec.OrbitSegments.Add(Seg(10000, 11000, 700000));
            rec.OrbitSegments.Add(Seg(11000, 12000, 900000));
            var committed = new List<Recording> { rec };
            Copy(0, 4L, OlderPid);
            Copy(0, 5L, NewerPid);
            GhostMapPresence.ghostOrbitEpochShift[OlderPid] = 4000;
            GhostMapPresence.ghostOrbitBounds[OlderPid] = (14000, 15000);
            GhostMapPresence.ghostOrbitEpochShift[NewerPid] = 5000;
            GhostMapPresence.ghostOrbitBounds[NewerPid] = (15000, 16000);

            int spawned = GhostPlayback.MaxSpawnsPerFrame; // no new copies this frame
            GhostMapPresence.EnsureOverlapInstances(
                0, rec, 15500, committed, GhostPlaybackLogic.LoopUnitSet.Empty, ref spawned);

            var only = Assert.Single(Applied);
            Assert.Equal(OlderPid, only.pid);
            Assert.Equal(900000, only.segment.semiMajorAxis);
            Assert.Equal(4000, only.shift);
        }

        [UnityEntryFact]
        public void LandedCopy_IsNotAskedForANextOrbitEveryFrame()
        {
            Prefix(typeof(GhostMapPresence), "ApplyOrbitToVessel", nameof(NoteApply));
            Prefix(typeof(GhostMapPresence), "ResolveMapPresenceGhostSource", nameof(CountSourceAsk));
            // Recorded 10000..13000: one orbit to 11000, then on the ground; looped every 2000 s. Launch 2
            // left at 14000 and stands on the ground from 15000 on.
            var rec = new Recording
            {
                RecordingId = "r", VesselName = "V", LoopPlayback = true, LoopIntervalSeconds = 2000,
                LoopTimeUnit = LoopTimeUnit.Sec,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 10000, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 13000, bodyName = "Kerbin" });
            rec.OrbitSegments.Add(Seg(10000, 11000, 700000));
            rec.TrackSections.Add(new TrackSection
            {
                startUT = 11000, endUT = 13000, referenceFrame = ReferenceFrame.Absolute,
                environment = SegmentEnvironment.SurfaceStationary,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 11000, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 13000, bodyName = "Kerbin" },
                },
            });
            var committed = new List<Recording> { rec };
            Copy(0, 2L, OlderPid);
            GhostMapPresence.ghostOrbitEpochShift[OlderPid] = 4000;
            GhostMapPresence.ghostOrbitBounds[OlderPid] = (14000, 15000);

            for (int frame = 0; frame < 3; frame++)
            {
                int spawned = GhostPlayback.MaxSpawnsPerFrame;
                GhostMapPresence.EnsureOverlapInstances(
                    0, rec, 15500 + frame * 100, committed, GhostPlaybackLogic.LoopUnitSet.Empty, ref spawned);
            }

            Assert.Equal(0, sourcesAsked);
            Assert.Empty(Applied);
            Assert.Contains((0, 2L), Copies.Keys);
        }

        // ---- the lane's own host ------------------------------------------------------------------

        // V20M-jool-kerbin-player-loop: a Jool to Kerbin flight looped on Auto from UT 60393899.99, 20
        // launches in the air. The lane requires a Kerbin and a Sun orbit line at its first jump.
        [UnityEntryFact]
        public void JoolReturnLoop_EachLaunchsCopyIsSeededOnItsOwnBody()
        {
            Prefix(typeof(ShadowRenderDriver), "UnityFrame", nameof(FrameNine));
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(
                System.IO.Path.Combine(FixtureCorpus.HarnessSavesRoot(), "kerbin-return-recorded"));
            RecordingTree tree = Assert.Single(RecordingStore.CommittedTrees);
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            Recording rec = Assert.Single(committed);
            var mission = new Mission("m", tree.Id, "x")
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopAnchorUT = 60393899.994155549,
            };
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                mission, new List<RecordingTree> { tree }, committed, 30.0,
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose, false,
                out GhostPlaybackLogic.LoopUnit unit));
            Assert.True(unit.OverlapCadenceSeconds < unit.SpanEndUT - unit.SpanStartUT);

            const double firstJump = 94621776;
            var pids = new List<uint>();
            for (long cycle = 1; cycle <= 20; cycle++)
            {
                uint pid = 900u + (uint)cycle;
                pids.Add(pid);
                Copy(0, cycle, pid);
                GhostMapPresence.ghostOrbitEpochShift[pid] =
                    unit.PhaseAnchorUT + cycle * unit.OverlapCadenceSeconds - unit.SpanStartUT;
            }
            var scene = new Scene
            {
                Rec = rec, Units = DescentTriggerDirectPathHazardTests.UnitSet(unit), Now = firstJump, GhostPids = pids,
            };

            ShadowRenderDriver.RunFrame(scene);
            Assert.Equal("Kerbin", SeedBody(901u));
            Assert.Equal("Sun", SeedBody(910u));
            Assert.Equal("Jool", SeedBody(920u));

            // One clock for the whole unit (what a copy without its own launch time falls back to) puts
            // all of them round Jool, the lane's reading before the fix.
            GhostMapPresence.ghostOrbitEpochShift.Clear();
            ShadowRenderDriver.Reset();
            ShadowRenderDriver.RunFrame(scene);
            Assert.All(pids, pid => Assert.Equal("Jool", SeedBody(pid)));
        }

        private static string SeedBody(uint pid)
        {
            Assert.True(ShadowRenderDriver.TryGetFreshStockConicSeed(pid, 9, out _, out string body), "no seed " + pid);
            return body;
        }
    }
}
