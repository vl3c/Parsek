using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The clips of B9 Aerospace's own animation modules: the F119's nozzle, the engine pods'
    /// heat and the shock ramps of the intakes.</summary>
    [Collection("Sequential")]
    public class GhostB9ClipDriveTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostB9ClipDriveTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private const uint Pid = 4242u;
        private const int Dry = 0;
        private const int Wet = 1;

        // The F119 of B9 Aerospace 6.6.0, with its curves as straight lines.
        private static GhostB9ClipDrive F119() => new GhostB9ClipDrive
        {
            kind = GhostB9ClipKind.EngineMultiMode,
            throttlePrimary = t => 1f - t,
            throttleSecondary = t => 0.7f * t,
            machPrimary = m => m / 4f,
            machSecondary = m => m / 4f,
            shutdownState = 0f,
            idleState = 1f,
            idleThreshold = 0.01f,
            secondMode = new[] { false, true },
        };

        private static GhostB9ClipDrive Ramp() => new GhostB9ClipDrive
        {
            kind = GhostB9ClipKind.Intake,
            machPrimary = m => (m - 1f) / 3f,
            closedState = 0.25f,
        };

        private static NozzleGlowInfo Glow(GhostB9ClipDrive drive, float responseSpeed, params int[] engines)
        {
            var glow = new NozzleGlowInfo
            {
                partPersistentId = Pid,
                moduleName = "ModuleB9Animate",
                animationName = "clip",
                approachRate = GhostPlaybackLogic.ComputeNozzleGlowRate(responseSpeed),
                moduleKeys = new ulong[engines.Length],
                modulePowers = new float[engines.Length],
                drive = drive,
            };
            for (int i = 0; i < engines.Length; i++)
                glow.moduleKeys[i] = FlightRecorder.EncodeEngineKey(Pid, engines[i]);
            return glow;
        }

        private static GhostPlaybackState Playing(NozzleGlowInfo glow, double startUT)
        {
            var state = new GhostPlaybackState
            {
                nozzleGlows = new List<NozzleGlowInfo> { glow },
                nozzleGlowStartUT = startUT,
            };
            GhostPlaybackLogic.RestartNozzleGlows(state);
            return state;
        }

        private static PartEvent Throttle(double ut, int engine, float power) => new PartEvent
        {
            ut = ut, partPersistentId = Pid, moduleIndex = engine,
            eventType = power > 0f ? PartEventType.EngineThrottle : PartEventType.EngineShutdown, value = power,
        };

        [Theory]
        [InlineData("ModuleB9AnimateThrottle", true)]
        [InlineData("ModuleB9AnimateEngineMultiMode", true)]
        [InlineData("ModuleB9AnimateIntake", true)]
        [InlineData("ModuleB9AnimateBase", false)]
        [InlineData("FXModuleAnimateThrottle", false)]
        [InlineData(null, false)]
        public void IsModule_KnowsTheThree(string name, bool expected)
            => Assert.Equal(expected, GhostB9ClipDrive.IsModule(name));

        [Fact]
        public void MultiMode_NeverRunIsShutDown_ThenAClosedThrottleIsIdle()
        {
            GhostB9ClipDrive drive = F119();
            Assert.Equal(0f, drive.Target(new[] { 0f, 0f }));
            Assert.Equal(0.25f, drive.Target(new[] { 0.75f, 0f }), 1e-3f);
            Assert.Equal(1f, drive.Target(new[] { 0f, 0f }));
        }

        [Fact]
        public void MultiMode_TheRunningModesCurvesAndTheMachAdd()
        {
            GhostB9ClipDrive drive = F119();
            drive.mach = 1f;
            Assert.Equal(0.45f, drive.Target(new[] { 0.8f, 0f }), 1e-3f);
            Assert.Equal(0.95f, drive.Target(new[] { 0f, 1f }), 1e-3f);
            drive.mach = 3f;
            Assert.Equal(1f, drive.Target(new[] { 0f, 1f }));
        }

        [Fact]
        public void Intake_FollowsTheMachAndStandsAtItsClosedEnd()
        {
            GhostB9ClipDrive drive = Ramp();
            Assert.Equal(0f, drive.Target(new float[0]));
            drive.mach = 2.5f;
            Assert.Equal(0.5f, drive.Target(new float[0]), 1e-3f);
            drive.mach = 9f;
            Assert.Equal(1f, drive.Target(null));
            drive.open = false;
            Assert.Equal(0.25f, drive.Target(null));
        }

        [Fact]
        public void Throttle_IsTheEnginesOwn()
        {
            var drive = new GhostB9ClipDrive { kind = GhostB9ClipKind.Throttle };
            Assert.False(drive.ReadsMach);
            Assert.Equal(0.4f, drive.Target(new[] { 0.4f }), 1e-3f);
            Assert.Equal(0f, drive.Target(new[] { 0f }));
        }

        [Fact]
        public void EngineEvents_MoveTheNozzleByTheRunningMode()
        {
            NozzleGlowInfo glow = Glow(F119(), 0.02f, Dry, Wet);
            GhostPlaybackState state = Playing(glow, 100.0);
            Assert.Equal(0f, glow.targetLevel);
            GhostPlaybackLogic.ApplyNozzleGlowEvent(state, Throttle(110.0, Dry, 1f));
            Assert.Equal(0f, glow.targetLevel);
            GhostPlaybackLogic.ApplyNozzleGlowEvent(state, Throttle(120.0, Dry, 0f));
            GhostPlaybackLogic.ApplyNozzleGlowEvent(state, Throttle(120.0, Wet, 1f));
            Assert.Equal(0.7f, glow.targetLevel, 1e-3f);
            // responseSpeed 0.02: 1 percent of the rest a physics step, half way after 1.38 s.
            Assert.Equal(0.35f, GhostPlaybackLogic.NozzleGlowScalarAt(glow, 121.38), 1e-2f);
        }

        [Fact]
        public void ARestart_ForgetsThatTheEngineRan_UnlessTheSnapshotHasItOn()
        {
            NozzleGlowInfo glow = Glow(F119(), 0.02f, Dry, Wet);
            GhostPlaybackState state = Playing(glow, 100.0);
            GhostPlaybackLogic.ApplyNozzleGlowEvent(state, Throttle(110.0, Dry, 1f));
            GhostPlaybackLogic.ApplyNozzleGlowEvent(state, Throttle(111.0, Dry, 0f));
            Assert.Equal(1f, glow.targetLevel);
            GhostPlaybackLogic.RestartNozzleGlows(state);
            Assert.Equal(0f, glow.targetLevel);
            glow.drive.litAtStart = true;
            GhostPlaybackLogic.RestartNozzleGlows(state);
            Assert.Equal(1f, glow.targetLevel);
        }

        [Fact]
        public void TheFirstMachReading_CountsFromTheRecordingsStart_ALaterOneFromItsFrame()
        {
            NozzleGlowInfo glow = Glow(Ramp(), 0.05f);
            GhostPlaybackState state = Playing(glow, 100.0);
            // A watch that begins 60 s in, at mach 2.5: the ramp has long arrived.
            GhostPlaybackLogic.RetargetB9Clip(state, glow, 2.5f, 160.0);
            Assert.Equal(0.5f, GhostPlaybackLogic.NozzleGlowScalarAt(glow, 160.0), 1e-3f);
            GhostPlaybackLogic.RetargetB9Clip(state, glow, 4f, 161.0);
            Assert.Equal(1f, glow.targetLevel, 1e-3f);
            Assert.Equal(0.5f, GhostPlaybackLogic.NozzleGlowScalarAt(glow, 161.0), 1e-3f);
            Assert.InRange(GhostPlaybackLogic.NozzleGlowScalarAt(glow, 161.5), 0.6f, 0.9f);
            Assert.Contains(logLines, l => l.Contains("[GhostFx]") && l.Contains("B9 clip pid=4242")
                && l.Contains("target=0.500 mach=2.50"));
        }

        [Fact]
        public void AMachChange_WakesASettledPose()
        {
            NozzleGlowInfo glow = Glow(Ramp(), 0.05f);
            GhostPlaybackState state = Playing(glow, 100.0);
            var pose = new NozzlePoseInfo { partPersistentId = Pid, settled = true };
            var other = new NozzlePoseInfo { partPersistentId = Pid + 1, settled = true };
            state.nozzlePoses = new List<NozzlePoseInfo> { pose, other };
            GhostPlaybackLogic.RetargetB9Clip(state, glow, 0.5f, 101.0);
            Assert.True(pose.settled);
            GhostPlaybackLogic.RetargetB9Clip(state, glow, 2f, 102.0);
            Assert.False(pose.settled);
            Assert.True(other.settled);
        }

        [Fact]
        public void ResolveB9ThrottleEngines_ByIdOrTheFirst()
        {
            var ids = new List<string> { "Dry", "Wet" };
            Assert.Equal(new[] { 1 }, GhostVisualBuilder.ResolveB9ThrottleEngines("Wet", ids));
            Assert.Equal(new[] { 0 }, GhostVisualBuilder.ResolveB9ThrottleEngines(null, ids));
            Assert.Empty(GhostVisualBuilder.ResolveB9ThrottleEngines("Afterburner", ids));
            Assert.Empty(GhostVisualBuilder.ResolveB9ThrottleEngines("", new List<string>()));
        }

        [Fact]
        public void ResolveB9ModeEngines_NeedsBothNames()
        {
            var ids = new List<string> { "Wet", "Dry" };
            Assert.Equal(new[] { 1, 0 }, GhostVisualBuilder.ResolveB9ModeEngines(ids, "Dry", "Wet", out bool[] second));
            Assert.Equal(new[] { false, true }, second);
            Assert.Empty(GhostVisualBuilder.ResolveB9ModeEngines(ids, "Dry", null, out _));
        }

        [Fact]
        public void AnyEngineIgnited_ReadsTheSavedEngines()
        {
            var part = new ConfigNode("PART");
            ConfigNode engine = part.AddNode("MODULE");
            engine.AddValue("name", "ModuleEnginesFX");
            engine.AddValue("EngineIgnited", "False");
            Assert.False(GhostVisualBuilder.AnyEngineIgnited(part));
            engine.SetValue("EngineIgnited", "True");
            Assert.True(GhostVisualBuilder.AnyEngineIgnited(part));
            Assert.False(GhostVisualBuilder.AnyEngineIgnited(null));
        }

        [Theory]
        [InlineData(0f, true)]
        [InlineData(0.02f, true)]
        [InlineData(90f, false)]
        public void OnlyADeployThatBringsEveryPartBack_CanBeALoop(float endsApartDeg, bool returns)
        {
            var still = new DeployableTransformState
            {
                stowedRot = UnityEngine.Quaternion.identity, deployedRot = UnityEngine.Quaternion.identity,
                stowedScale = UnityEngine.Vector3.one, deployedScale = UnityEngine.Vector3.one,
            };
            DeployableTransformState turned = still;
            turned.deployedRot = TrajectoryMath.PureAngleAxis(endsApartDeg, UnityEngine.Vector3.up);
            Assert.True(GhostVisualBuilder.EveryMoveReturns(null));
            Assert.Equal(returns, GhostVisualBuilder.EveryMoveReturns(
                new List<DeployableTransformState> { still, turned }));
        }
    }
}
