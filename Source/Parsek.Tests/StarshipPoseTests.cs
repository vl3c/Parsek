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
    /// Starship Expansion Project's flaps and Starship Launch Expansion's tower arms, from the recorder's
    /// readings to the ghost's pose. The stand-ins carry the member names and defaults of the mods' modules.
    /// </summary>
    [Collection("Sequential")]
    public class StarshipPoseTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const int Extension = 0, Speed = 1;
        private const string Flap = ModPartModuleTable.StarshipFlapModuleName;
        private const string Tower = ModPartModuleTable.StarshipTowerModuleName;

        private readonly Planetarium previousPlanetarium;

        public StarshipPoseTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class FlapStub : PartModule
        {
            public float deployAngle, controlAuthority, actuatorSpeed;
            public bool deploy;
            public string transformName;
            public Vector2 ctrlSurfaceRange;
        }

        private sealed class TowerStub : PartModule
        {
            public float ExtensionLimit, ExtensionSpeed;
            public string AnimationName;
            public float AnimationSpeed, AnimationMaxVelocity, MaxExtension;
            public bool ConvertUnits;
        }

        // The stand-ins are made without their constructor, so the defaults are given here.
        private static FlapStub MakeFlap()
        {
            var flap = Module<FlapStub>(Flap);
            flap.deployAngle = flap.actuatorSpeed = 50f;
            flap.controlAuthority = 40f;
            flap.transformName = "ActuateMesh";
            flap.ctrlSurfaceRange = new Vector2(0f, 78f);
            return flap;
        }

        private static TowerStub MakeArm()
        {
            var arm = Module<TowerStub>(Tower);
            arm.ExtensionSpeed = arm.AnimationMaxVelocity = 2f;
            arm.AnimationName = "MechazillaTrolleys";
            arm.AnimationSpeed = 0.30769f;
            arm.MaxExtension = 65f;
            arm.ConvertUnits = true;
            return arm;
        }

        private static ModPoseRow Pose(string module, int slot = 0) => ModPartModuleTable.RowsOf(module)[0].poses[slot];

        private static Side SideOf(Vessel v, bool background) => background ? BackgroundSide(v) : ActiveSide(v);

        private static IEnumerable<(double, int, float)> Poses(Side side)
        {
            Assert.All(side.Events(), e => Assert.Equal((PartEventType.ModulePoseSet, Pid), (e.eventType, e.partPersistentId)));
            // The recorder is not seeded here, so its first reading at 1000 writes what a seed would hold.
            return side.Events().Where(e => e.ut > 1000.0).Select(e => (e.ut, e.moduleIndex, e.value));
        }

        private static GhostPartEventOutcome Apply(GhostPlaybackState state, double ut, float value, int ordinal)
            => GhostPlaybackLogic.ApplyModPoseEvent(state, new PartEvent
            {
                ut = ut, partPersistentId = Pid, eventType = PartEventType.ModulePoseSet, value = value, moduleIndex = ordinal,
            }, 10.0);

        private static GhostPlaybackState StateWith(ModPoseGhostInfo pose) => new GhostPlaybackState
        {
            vesselName = "Starship",
            synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modPoses = new List<ModPoseGhostInfo> { pose } },
        };

        // ------------------------------------------------------------- both recorders

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFlap_RecordsItsAngleOnlyWhileItIsDeployed(bool background)
        {
            var flap = MakeFlap();
            Side side = SideOf(MakeVessel("SEP.24.SHIP.FWD.LEFT", flap), background);
            side.Poll(1010.0);
            flap.deployAngle = 60f;
            side.Poll(1011.0);
            flap.deploy = true;
            side.Poll(1012.0);
            flap.deployAngle = 70f;
            side.Poll(1013.0);
            flap.deploy = false;
            side.Poll(1014.0);
            Assert.Equal(new[] { (1012.0, 0, 60f), (1013.0, 0, 70f), (1014.0, 0, 0f) }, Poses(side));
        }

        // catches: an event for each physics tick of a dragged slider, and a last place that is never written.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ADraggedSlider_WritesAtMostFourTimesASecond_AndItsLastPlace(bool background)
        {
            var arm = MakeArm();
            Side side = SideOf(MakeVessel("SLE.SS.OLIT.MZ", arm), background);
            side.Poll(1000.0);
            for (int i = 1; i <= 50; i++)
            {
                arm.ExtensionLimit = i;
                side.Poll(1000.0 + i * 0.02);
            }
            for (int i = 51; i < 70; i++) side.Poll(1000.0 + i * 0.02);
            List<(double ut, int, float value)> written = Poses(side).ToList();
            Assert.InRange(written.Count, 4, 5);
            Assert.Equal((1000.02, 1f), (written[0].ut, written[0].value));
            Assert.Equal(50f, written.Last().value);
            for (int i = 1; i < written.Count; i++) Assert.True(written[i].ut - written[i - 1].ut >= 0.25 - 1e-9);
        }

        [Fact]
        public void ASliderStillHeldBack_IsWrittenAtTheHandOverToTheBackground()
        {
            var arm = MakeArm();
            Side side = ActiveSide(MakeVessel("SLE.SS.OLIT.MZ", arm));
            side.Poll(1000.0);
            arm.ExtensionLimit = 5f;
            side.Poll(1001.0);
            arm.ExtensionLimit = 6f;
            side.Poll(1001.1);
            side.HandOver();
            side.HandOver();
            Assert.Equal(new[] { (1001.0, 0, 5f), (1001.1, 0, 6f) }, Poses(side));
        }

        [Fact]
        public void AnArm_RecordsItsSpeedAsAPoseOfItsOwn_AndTheSecondArmCountsOn()
        {
            var right = MakeArm();
            var left = MakeArm();
            Side side = ActiveSide(MakeVessel("SLE.SS.OLIT.MZ", right, left));
            side.Poll(1000.0);
            left.ExtensionSpeed = 1f;
            left.ExtensionLimit = 20f;
            side.Poll(1001.0);
            Assert.Equal(new[] { (1001.0, 2 + Extension, 20f), (1001.0, 2 + Speed, 1f) }, Poses(side));
        }

        [Fact]
        public void TheSnapshot_GivesAFlapInItsDeployedAngle_AndAStowedOneNone()
        {
            SnapshotPartBaseline Read(string deploy)
                => GhostVisualBuilder.TryParseSnapshotPartBaseline(WithDeploy(deploy));
            Assert.Equal(60f, Assert.Single(Read("True").modPoseTargets).Value);
            Assert.Equal(0f, Assert.Single(Read("False").modPoseTargets).Value);
            // A flap saved without the flag is a stowed one, as the module loads it.
            Assert.Equal(0f, ModPartPoses.ReadSaved(Pose(Flap), PartNode((Flap, "deployAngle", "60")).GetNode("MODULE")));
        }

        private static ConfigNode WithDeploy(string deploy)
        {
            ConfigNode part = PartNode((Flap, "deployAngle", "60"));
            part.GetNode("MODULE").AddValue("deploy", deploy);
            return part;
        }

        // ------------------------------------------------------------- the ghost

        [Fact]
        public void ATowersArm_RunsAtTheSpeedTheModuleWould()
        {
            var trolleys = MakeArm();
            GhostVisualBuilder.ResolveModPoseClipScale(
                Pose(Tower), trolleys, 10f, out double full, out double perSpeed, out double atFull);
            Assert.Equal(65.0, full);
            // 65 metres in a clip of 10 seconds played at 0.30769: 2 metres a second at the full speed of 2.
            Assert.Equal(2.0, atFull, 3);
            Assert.Equal(1.0, perSpeed, 3);

            trolleys.ConvertUnits = false;
            GhostVisualBuilder.ResolveModPoseClipScale(Pose(Tower), trolleys, 10f, out full, out perSpeed, out atFull);
            Assert.Equal(100.0, full);
            Assert.Equal(atFull / 100.0, perSpeed, 9);
        }

        [Fact]
        public void AChangeOfSpeed_CountsFromWhereTheArmStands_AndARestartTakesItBack()
        {
            var arm = new ModPoseGhostInfo
            {
                partPersistentId = Pid, ordinal = Extension, speedOrdinal = Speed, unitsPerSpeed = 1.0,
                minValue = 0.0, maxValue = 65.0,
            };
            GhostPlaybackState state = StateWith(arm);
            GhostPlaybackLogic.ApplyModPoseBaseline(state, Pid, new SnapshotPartBaseline
            {
                modPoseTargets = new List<KeyValuePair<int, float>>
                {
                    new KeyValuePair<int, float>(Extension, 10f), new KeyValuePair<int, float>(Speed, 2f),
                },
            });
            Assert.Equal((10.0, 2.0), (arm.writtenValue, arm.unitsPerSecond));

            Assert.Equal(GhostPartEventOutcome.Applied, Apply(state, 100.0, 40f, Extension));
            Assert.Equal(20.0, GhostPlaybackLogic.ModPoseShownAt(arm, 105.0), 6);
            Assert.Equal(GhostPartEventOutcome.Applied, Apply(state, 105.0, 0.5f, Speed));
            Assert.Equal(GhostPartEventOutcome.AlreadyInState, Apply(state, 105.0, 0.5f, Speed));
            Assert.Equal(20.0, GhostPlaybackLogic.ModPoseShownAt(arm, 105.0), 6);
            Assert.Equal(25.0, GhostPlaybackLogic.ModPoseShownAt(arm, 115.0), 6);
            Assert.Equal(40.0, GhostPlaybackLogic.ModPoseShownAt(arm, 900.0), 6);

            GhostPlaybackLogic.RestartModPartMotion(state);
            Assert.Equal((10.0, 2.0), (GhostPlaybackLogic.ModPoseShownAt(arm, 60.0), arm.unitsPerSecond));
        }

        // catches: a pose whose speed is not recorded running at one unit a second, because every event walk
        // from the first event on starts with a restart.
        [Fact]
        public void ARestart_KeepsTheRateOfAPoseWhoseSpeedIsNotRecorded()
        {
            var flap = new ModPoseGhostInfo { partPersistentId = Pid, unitsPerSecond = 50.0 };
            GhostPlaybackState state = StateWith(flap);
            GhostPlaybackLogic.RestartModPartMotion(state);
            Apply(state, 100.0, 60f, 0);
            Assert.Equal(50.0, GhostPlaybackLogic.ModPoseShownAt(flap, 101.0), 6);
        }

        [Fact]
        public void AFlap_StopsAtTheEndsOfItsRange_WithTheSteeringOnTop()
        {
            var flap = new ModPoseGhostInfo { partPersistentId = Pid, unitsPerSecond = 50.0, minValue = 0.0, maxValue = 78.0 };
            GhostPlaybackState state = StateWith(flap);
            Apply(state, 100.0, 50f, 0);
            Assert.Equal(25.0, GhostPlaybackLogic.ModPoseShownAt(flap, 100.5), 6);
            flap.steer = 12f;
            Assert.Equal(62.0, GhostPlaybackLogic.ModPoseShownAt(flap, 110.0), 6);
            flap.steer = 40f;
            Assert.Equal(78.0, GhostPlaybackLogic.ModPoseShownAt(flap, 110.0), 6);
            // An axis key can leave a negative angle; the module stops at 0.
            flap.steer = 0f;
            Apply(state, 120.0, -30f, 0);
            Assert.Equal(0.0, GhostPlaybackLogic.ModPoseShownAt(flap, 130.0), 6);
        }

        // catches: the angle put after the flap's own rest, which turns a slanted flap about the wrong line.
        [Fact]
        public void AFlap_TurnsAboutItsParentsAxis()
        {
            Quaternion rest = TrajectoryMath.PureAngleAxis(90f, new Vector3(0f, 0f, 1f));
            var flap = new ModPoseGhostInfo { anglesPerDegree = new Vector3(1f, 0f, 0f), after = rest };
            Quaternion shown = GhostPlaybackLogic.ModPoseRotation(flap, 90.0);
            // The flap's own right points along its parent's up; a quarter turn about the parent's right
            // brings that to the parent's forward.
            Vector3 right = TrajectoryMath.PureRotateVector(shown, new Vector3(1f, 0f, 0f));
            Assert.Equal(1.0, (double)right.z, 4);
            Assert.Equal(0.0, (double)right.x, 4);
            Assert.Equal(0.0, (double)right.y, 4);
        }

        [Fact]
        public void TheFlapsRow_ReadsItsRangeAndRateFromTheModule()
        {
            var flap = MakeFlap();
            Assert.Equal(50.0, GhostVisualBuilder.ResolveModPoseRate(Pose(Flap), flap), 4);
            Assert.True(ModPartMember.TryReadRange(flap, Pose(Flap).rangeField, out Vector2 range));
            Assert.Equal((0f, 78f), (range.x, range.y));
            Assert.False(ModPartMember.TryReadRange(flap, null, out _));
            Assert.False(ModPartMember.TryReadRange(flap, "deployAngle", out _));
        }
    }
}
