using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A loop's crash that warp skipped long ago does not explode on the frame the warp drops, in
    /// flight and at the Space Center (todo LOOP-CRASH-LATE-AND-AUTO-QUEUE).
    /// </summary>
    [Collection("Sequential")]
    public class LoopCrashAgeTests : IDisposable
    {
        private const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly Harmony harmony = new Harmony("parsek.loop-crash-age." + Guid.NewGuid().ToString("N"));
        private static int kscExplosions;

        public LoopCrashAgeTests()
        {
            Reset();
            GhostPlaybackEngine.MeshTraceUTOverrideForTesting = () => 12345.0;
        }

        public void Dispose()
        {
            harmony.UnpatchAll(harmony.Id);
            GhostPlaybackEngine.MeshTraceUTOverrideForTesting = null;
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GhostPlaybackLogic.ResetForTesting();
            kscExplosions = 0;
        }

        // ---- flight ---------------------------------------------------------------------------

        // Flight 100..200 that ends Destroyed, launched every 500 s. The ghost was hidden by warp in
        // cycle 0 and is drawn again at the given time.
        private static bool ExplodesInFlight(double ut, float warp = 1f)
        {
            var traj = new MockTrajectory { RecordingId = "x", VesselName = "V" }.WithTimeRange(100, 200).WithLoop(500);
            traj.TerminalStateValue = TerminalState.Destroyed;
            var engine = new GhostPlaybackEngine(new NoopPositioner());
            engine.ResolvePlaybackDistanceOverride = (i, t, s, u) => 1500.0;
            engine.ResolvePlaybackActiveVesselDistanceOverride = (i, t, s, u) => 1200.0;
            engine.DestroyGhostResourcesOverrideForTesting = s => { };
            while (engine.FrameSpawnCountForTesting < GhostPlayback.MaxSpawnsPerFrame)
                engine.IncrementFrameSpawnCountForTesting();
            engine.ghostStates[0] = new GhostPlaybackState
            {
                ghost = LoopCycleColourResetTests.Alive<GameObject>(), loopCycleIndex = 0, vesselName = "V",
            };
            // The explosion plays through Unity; headless that call is refused.
            Exception ex = Record.Exception(() => engine.UpdateLoopingPlaybackForTesting(
                0, traj, new TrajectoryPlaybackFlags { recordingId = "x", chainEndUT = 200 },
                new FrameContext { currentUT = ut, warpRate = warp, protectedIndex = -1,
                    protectedLoopCycleIndex = -1, autoLoopIntervalSeconds = 500 },
                false, false));
            return ex != null && ex.ToString().Contains("PlayDestroyedExplosion");
        }

        [UnityEntryFact]
        public void Flight_CycleBoundary_CrashFortyLaunchesOld_IsQuiet()
            => Assert.False(ExplodesInFlight(100.0 + 500.0 * 40 + 50.0));

        [UnityEntryFact]
        public void Flight_PauseWindow_CrashThreeHundredSecondsOld_IsQuiet()
            => Assert.False(ExplodesInFlight(500.0));

        [UnityEntryFact]
        public void Flight_FreshCrash_StillExplodes()
            => Assert.True(ExplodesInFlight(200.5));

        // Above 1x one drawn frame steps many game seconds: a crash in view there still explodes.
        [UnityEntryFact]
        public void Flight_CrashOneFrameOldAtWarp_StillExplodes()
            => Assert.True(ExplodesInFlight(204.0, warp: 50f));

        [Theory]
        [InlineData(2.0, 1f, false)]
        [InlineData(2.1, 1f, true)]
        [InlineData(2.1, 0f, true)]
        [InlineData(99.0, 50f, false)]
        [InlineData(101.0, 50f, true)]
        [InlineData(-5.0, 1f, false)]
        [InlineData(double.NaN, 1f, false)]
        public void EndIsTooOld_TwoRealSecondsPastIt(double age, float warp, bool tooOld)
            => Assert.Equal(tooOld, GhostPlaybackEngine.IsCycleEndTooOldForEffects(age, warp));

        [Fact]
        public void EndAge_CountsFromTheEndOfThatLaunch()
        {
            Assert.Equal(300, GhostPlaybackEngine.CycleEndAgeSeconds(500, 100, 100, 500, 0));
            Assert.Equal(-100, GhostPlaybackEngine.CycleEndAgeSeconds(600, 100, 100, 500, 1));
        }

        private sealed class NoopPositioner : IGhostPositioner
        {
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) { }
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double a, out double b)
            { a = double.NaN; b = double.NaN; return false; }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) { }
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) { }
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) { }
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 p)
            { p = default(Vector3); return false; }
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
                => default(ZoneRenderingResult);
        }

        // ---- Space Center ---------------------------------------------------------------------

        public static bool NoteExplosion() { kscExplosions++; return false; }
        public static bool Placed(ref bool __result) { __result = true; return false; }
        internal static bool NotSpawned(ref GhostPlaybackState __result) { __result = null; return false; }
        public static bool Skip() => false;

        private void Patch(string method, string prefix)
        {
            foreach (MethodInfo m in typeof(ParsekKSC).GetMethods(I | S))
                if (m.Name == method && !m.IsGenericMethod)
                    harmony.Patch(m, prefix: new HarmonyMethod(typeof(LoopCrashAgeTests).GetMethod(prefix, S)));
        }

        private int KscExplosionsAt(double ut, GhostPlaybackLogic.LoopUnitSet units = null)
        {
            Patch("TriggerExplosionIfDestroyed", nameof(NoteExplosion));
            Patch("PositionGhostAtLoopEndpoint", nameof(Placed));
            Patch("SpawnKscGhost", nameof(NotSpawned));
            Patch("DestroyKscGhost", nameof(Skip));
            var rec = new Recording
            {
                RecordingId = "x", VesselName = "V", LoopPlayback = units == null, LoopIntervalSeconds = 500,
                LoopTimeUnit = LoopTimeUnit.Sec, TerminalStateValue = TerminalState.Destroyed,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 200, bodyName = "Kerbin" });
            var ksc = (ParsekKSC)FormatterServices.GetUninitializedObject(typeof(ParsekKSC));
            var ghosts = new Dictionary<int, GhostPlaybackState>
            {
                [0] = new GhostPlaybackState
                    { ghost = LoopCycleColourResetTests.Alive<GameObject>(), loopCycleIndex = 0, pauseHidden = true },
            };
            typeof(ParsekKSC).GetField("kscGhosts", I).SetValue(ksc, ghosts);
            typeof(ParsekKSC).GetField("currentLoopUnits", I)
                .SetValue(ksc, units ?? GhostPlaybackLogic.LoopUnitSet.Empty);
            double target = 100 + (ut - 100) % 500;
            typeof(ParsekKSC).GetMethod("UpdateSingleGhostKsc", I).Invoke(ksc, new object[]
            {
                0, rec, ut, Math.Min(target, 200), (long)((ut - 100) / 500), true, target > 200, 1f, false, false,
            });
            return kscExplosions;
        }

        [UnityEntryFact]
        public void SpaceCenter_CycleChange_CrashFortyLaunchesOld_IsQuiet()
            => Assert.Equal(0, KscExplosionsAt(100.0 + 500.0 * 40 + 50.0));

        [UnityEntryFact]
        public void SpaceCenter_PauseWindow_CrashThreeHundredSecondsOld_IsQuiet()
            => Assert.Equal(0, KscExplosionsAt(500.0));

        [UnityEntryFact]
        public void SpaceCenter_FreshCrash_StillExplodes()
            => Assert.Equal(1, KscExplosionsAt(200.5));

        [UnityEntryFact]
        public void SpaceCenter_MissionLoopMember_CycleChangeInMidCycle_IsQuiet()
        {
            // The same flight looped by its mission: the new launch is already 50 s in.
            var unit = new GhostPlaybackLogic.LoopUnit(0, new[] { 0 }, 100, 200, 500, 100, 500);
            Assert.Equal(0, KscExplosionsAt(650.0, DescentTriggerDirectPathHazardTests.UnitSet(unit)));
        }
    }
}
