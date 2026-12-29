using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Ferram Aerospace Research's control surface (todo FERRAM-CHUTES-AND-FLAPS): its flap steps and its
    /// spoiler, from the recorder's readings to the ghost's pose, and its steering. The stand-in carries the
    /// member names of Ferram 0.17's FARControllableSurface.
    /// </summary>
    [Collection("Sequential")]
    public class FerramSurfaceTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const string Surface = ModPartModuleTable.FerramSurfaceModuleName;

        private readonly Planetarium previousPlanetarium;

        public FerramSurfaceTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = _ => { };
            previousPlanetarium = InstallPlanetarium(1000.0);
            SurfaceStub.timeConstantFlap = 10.0;
            SurfaceStub.timeConstantSpoiler = 0.75;
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class SurfaceStub : PartModule
        {
            internal double desired;
            internal int workedOut;
            private double AoAdesiredFlap => desired;
            public static double timeConstantFlap { get; set; }
            public static double timeConstantSpoiler { get; set; }
            public string transformName;
            public float ctrlSurfFrac, maxdeflectFlap, maxdeflect;
            public float pitchaxis, yawaxis, rollaxis;
            public bool isFlap, isSpoiler;
            private bool justStarted;
            internal void Start() => justStarted = true;
            public void CalculateSurfaceFunctions() => workedOut++;
            private void AoAOffsetFromFlapDeflection() => desired = justStarted && workedOut == 1 ? -10.0 : desired;
        }

        // Module skips the constructor, so the fields are set here.
        private static SurfaceStub Make()
        {
            var s = Module<SurfaceStub>(Surface);
            s.transformName = "obj_ctrlSrf";
            s.ctrlSurfFrac = 0.8f;
            s.maxdeflectFlap = 15f;
            s.maxdeflect = 20f;
            s.pitchaxis = s.rollaxis = 100f;
            return s;
        }

        private static ModPoseRow Row => ModPartModuleTable.RowsOf(Surface).Single().poses.Single();

        private static ConfigNode Saved(params string[] kv)
        {
            var node = new ConfigNode("MODULE");
            node.AddValue("name", Surface);
            for (int i = 0; i < kv.Length; i += 2) node.AddValue(kv[i], kv[i + 1]);
            return node;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EachFlapStep_AndTheSpoiler_WriteTheTargetWithItsSide(bool background)
        {
            SurfaceStub flap = Make(), spoiler = Make();
            Vessel v = MakeVessel("plane", flap, spoiler);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            side.Poll(1010.0);
            Assert.Empty(side.Events());
            flap.desired = 5.0;
            side.Poll(1020.0);
            flap.desired = 10.0;
            spoiler.desired = -40.0;
            side.Poll(1030.0);
            side.Poll(1031.0);
            flap.desired = double.NaN;
            side.Poll(1032.0);
            spoiler.desired = 0.0;
            side.Poll(1040.0);
            Assert.All(side.Events(), e => Assert.Equal((PartEventType.ModulePoseSet, Pid), (e.eventType, e.partPersistentId)));
            Assert.Equal(new[] { (1020.0, 0, 5f), (1030.0, 0, 10f), (1030.0, 1, -40f), (1040.0, 1, 0f) },
                side.Events().Select(e => (e.ut, e.moduleIndex, e.value)));
        }

        [Theory]
        [InlineData(true, true, 1)]
        [InlineData(true, false, 0)]
        [InlineData(false, true, 0)]
        public void ARecordingThatStartsBeforeTheModulesFirstTick_HasItWorkOutTheFlap(bool starting, bool isFlap, int calls)
        {
            SurfaceStub s = Make();
            s.isFlap = isFlap;
            if (starting) s.Start();
            var sets = new PartTrackingSets();
            ModPartModulePoll.SeedPart(MakeVessel("plane", s).parts[0], sets, "Recorder");
            Assert.Equal(calls, s.workedOut);
            Assert.Equal(calls == 1 ? new[] { -10f } : new float[0], sets.modPoseTargets.Values);
        }

        // Ferram: the full deflection takes 10 s as a flap and 0.75 s as a spoiler, both settings of its own.
        [Fact]
        public void TheSpeed_IsTheSavedDeflectionOverTheModsOwnTime()
        {
            SurfaceStub s = Make();
            Assert.Equal(1.5, GhostVisualBuilder.ResolveModPoseRate(Row, s), 5);
            Assert.Equal(20.0, GhostVisualBuilder.ResolveModPoseRate(Row, s, Saved("isSpoiler", "True")), 5);
            Assert.Equal(60.0, GhostVisualBuilder.ResolveModPoseRate(Row, s, Saved("isSpoiler", "True", "maxdeflectFlap", "-45")), 4);
            Assert.Equal(4.5, GhostVisualBuilder.ResolveModPoseRate(Row, s, Saved("isSpoiler", "False", "maxdeflectFlap", "45")), 5);
            s.isSpoiler = true;
            Assert.Equal(20.0, GhostVisualBuilder.ResolveModPoseRate(Row, s), 5);
            SurfaceStub.timeConstantSpoiler = 3.0;
            Assert.Equal(5.0, GhostVisualBuilder.ResolveModPoseRate(Row, s), 5);
            SurfaceStub.timeConstantSpoiler = 0.0;
            Assert.Equal(1.0, GhostVisualBuilder.ResolveModPoseRate(Row, s), 5);
        }

        [Fact]
        public void TheTransform_TurnsByItsShareOfTheTarget()
        {
            Assert.Equal(0.8f, GhostVisualBuilder.ModPoseShare(Row, Make()));
            Assert.Equal(1f, GhostVisualBuilder.ModPoseShare(ModPartModuleTable.RowsOf(ModPartModuleTable.FirespitterAirBrakeModuleName)[0].poses[0], Make()));
            Assert.Equal((-1f, true, ModPoseKind.Turn), (Row.sign, Row.roundWhenXPointsBack, Row.kind));
        }

        [Fact]
        public void TheSteering_FollowsTheSavedAxes_ScaledLikeTheFlap()
        {
            var pose = new ModPoseGhostInfo { partPersistentId = Pid };
            ControlSurfaceGhostInfo c = GhostVisualBuilder.BuildModSteering(Row, Make(), null, pose);
            Assert.Equal((Pid, 16f, false, true, false), (c.partPersistentId, c.rangeDegrees, c.ignorePitch, c.ignoreYaw, c.ignoreRoll));
            Assert.Same(pose, c.flap);
            c = GhostVisualBuilder.BuildModSteering(Row, Make(),
                Saved("maxdeflect", "-10", "pitchaxis", "0", "yawaxis", "-50", "rollaxis", "0"), pose);
            Assert.Equal((8f, true, false, true), (c.rangeDegrees, c.ignorePitch, c.ignoreYaw, c.ignoreRoll));
            Assert.Null(GhostVisualBuilder.BuildModSteering(Row, Make(), Saved("maxdeflect", "0"), pose));
            Assert.Null(GhostVisualBuilder.BuildModSteering(Row, Make(), Saved("pitchaxis", "0", "rollaxis", "0"), pose));
            foreach (string other in new[] { ModPartModuleTable.FirespitterWingModuleName, ModPartModuleTable.FirespitterAirBrakeModuleName })
                Assert.Null(GhostVisualBuilder.BuildModSteering(ModPartModuleTable.RowsOf(other)[0].poses[0], Make(), null, pose));
        }

        [Fact]
        public void ASurfaceWithNoDeflection_StandsWhereItsFlapStands_AlsoAfterALoopRestart()
        {
            var built = new Quaternion(0.6f, 0f, 0f, 0.8f);
            var pose = new ModPoseGhostInfo { before = new Quaternion(0f, 0f, 0f, 1f), anglesPerDegree = new Vector3(1f, 0f, 0f) };
            var c = new ControlSurfaceGhostInfo();
            c.neutralRotations.Add(built);
            Assert.Equal(0.6f, GhostPlaybackLogic.ControlSurfaceRest(c, 0).x);
            c.flap = pose;
            Assert.Equal(0.6f, GhostPlaybackLogic.ControlSurfaceRest(c, 0).x);
            pose.writtenValue = 30.0;
            Assert.Equal(0.258819, (double)GhostPlaybackLogic.ControlSurfaceRest(c, 0).x, 4);
        }
    }
}
