using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Flexible Docking's tube (todo FLEXIBLE-DOCKING-TUBE): it goes out, its head shifts and tilts towards the
    /// other port, and it holds there while docked. The stand-in carries the member names of Flexible Docking
    /// 8.0.1.1's module.
    /// </summary>
    [Collection("Sequential")]
    public class FlexoTubeTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const string Tube = ModPartModuleTable.FlexoTubeModuleName;
        private const int ShiftY = 0, ShiftX = 1, TiltY = 2, TiltX = 3;

        private readonly List<string> logLines = new List<string>();
        private readonly Planetarium previousPlanetarium;

        public FlexoTubeTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class TubeStub : PartModule
        {
#pragma warning disable 0414
            public int targetYTransFrame, targetXTransFrame, targetYRotFrame, targetXRotFrame;
            public int lastYTransFrame, lastXTransFrame, lastYRotFrame, lastXRotFrame;
            public bool IsDeployed;
            private bool moving;
            public string state;
#pragma warning restore 0414

            public void SetMoving(bool on) => moving = on;
        }

        private static TubeStub Stub(bool deployed)
        {
            var tube = Module<TubeStub>(Tube);
            tube.IsDeployed = deployed;
            // OnStart puts the head in the middle.
            tube.lastYTransFrame = tube.lastXTransFrame = tube.lastYRotFrame = tube.lastXRotFrame = 200;
            return tube;
        }

        private static ModPoseRow[] Axes => ModPartModuleTable.RowsOf(Tube).Single(r => r.family == ModPartStateFamily.Pose).poses;

        private static ModPartModuleTests.Side SideOf(Vessel v, bool background)
            => background ? BackgroundSide(v) : ActiveSide(v);

        private static IEnumerable<(double, PartEventType, int, float)> Events(ModPartModuleTests.Side side)
            => side.Events().Select(e => (e.ut, e.eventType, e.eventType == PartEventType.ModulePoseSet ? e.moduleIndex : -1, e.value));

        // ------------------------------------------------------------- both recorders

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATubeGoesOut_ItsHeadMoves_AndItGoesIn(bool background)
        {
            TubeStub tube = Stub(deployed: false);
            // Left from the last approach: a stowed tube says nothing by them.
            tube.lastXTransFrame = 260;
            ModPartModuleTests.Side side = SideOf(MakeVessel("dmFlexoTube", tube), background);
            side.Poll(1010.0);
            Assert.Empty(side.Events());

            tube.IsDeployed = true;
            tube.SetMoving(true);
            side.Poll(1020.0);
            Assert.Equal(PartEventType.DeployableExtended, Assert.Single(side.Events()).eventType);
            tube.SetMoving(false);
            tube.lastXTransFrame = 200;
            side.Poll(1023.0);
            Assert.Single(side.Events());

            // Two frames of the clip a drawn frame, polled every fiftieth of a second: one event each ten.
            for (int i = 1; i <= 16; i++)
            {
                tube.lastYTransFrame = 200 - 2 * i;
                side.Poll(1030.0 + i * 0.02);
            }
            side.Poll(1030.6);
            Assert.Equal(4, side.Events().Count);
            side.Poll(1030.9);
            Assert.Equal(new[] { -10f, -20f, -30f, -32f }, side.Events().Skip(1).Select(e => e.value));
            Assert.All(side.Events().Skip(1), e => Assert.Equal((PartEventType.ModulePoseSet, ShiftY), (e.eventType, e.moduleIndex)));
            Assert.Equal(1030.32, side.Events().Last().ut, 6);

            tube.IsDeployed = false;
            side.Poll(1040.0);
            Assert.Equal(new[]
            {
                (1040.0, PartEventType.DeployableRetracted, -1, 0f), (1040.0, PartEventType.ModulePoseSet, ShiftY, 0f),
            }, Events(side).Skip(5));
        }

        [Fact]
        public void EachAxis_IsItsOwnPose_AndAWobbleOfAFrame_WritesNothing()
        {
            TubeStub tube = Stub(deployed: true);
            ModPartModuleTests.Side side = SideOf(MakeVessel("dmFlexoTube", tube), background: false);
            side.Poll(1000.0);
            tube.lastYTransFrame = 210;
            tube.lastXTransFrame = 220;
            tube.lastYRotFrame = 230;
            tube.lastXRotFrame = 160;
            side.Poll(1001.0);
            Assert.Equal(new[] { (ShiftY, 10f), (ShiftX, 20f), (TiltY, 30f), (TiltX, -40f) },
                side.Events().Where(e => e.eventType == PartEventType.ModulePoseSet).Select(e => (e.moduleIndex, e.value)));
            int written = side.Events().Count;
            for (int i = 0; i < 100; i++)
            {
                tube.lastYRotFrame = 230 + i % 3 - 1;
                side.Poll(1002.0 + i * 0.02);
            }
            Assert.Equal(written, side.Events().Count);
        }

        [Fact]
        public void ARecordingThatStartsDocked_SeedsTheTubeOutAndTheHeadWhereItIs()
        {
            TubeStub tube = Stub(deployed: true);
            tube.lastYTransFrame = 350;
            tube.lastXRotFrame = 197;
            var sets = new PartTrackingSets();
            ModPartModulePoll.SeedPart(MakeVessel("dmFlexoTube", tube).parts[0], sets, "Recorder");
            Assert.Equal(new[] { (ShiftY, 150f), (TiltX, -3f) }, PartStateSeeder.EmitSeedEvents(
                    sets, new Dictionary<uint, string> { { Pid, "dmFlexoTube" } }, 1000.0, "Recorder")
                .Where(e => e.eventType == PartEventType.ModulePoseSet).Select(e => (e.moduleIndex, e.value)));
            Assert.Single(sets.deployedAnimateGenericModules);
        }

        [Fact]
        public void AModuleOfAnotherShape_IsLeftOutWithOneLine()
        {
            Assert.Null(ModPartModulePoll.Cache(MakeVessel("t", Module<OtherStub>(Tube)), "Recorder"));
            Assert.Contains(logLines, l => l.Contains("[WARN][Recorder]") && l.Contains("FlexoTube"));
        }

        private sealed class OtherStub : PartModule
        {
        }

        // The head moves by where the other port is, never at the player's word; the tube itself does.
        [Fact]
        public void TheHeadsMotion_CountsAsAutomatic()
        {
            TubeStub tube = Stub(deployed: true);
            for (int axis = 0; axis < 4; axis++)
                Assert.True(ModPartPoses.IsAutomatic(new[] { "ModuleCommand", Tube }, _ => tube, axis));
            Assert.False(ModPartPoses.IsAutomatic(new[] { "ModuleCommand", Tube }, _ => tube, 4));
        }

        // ------------------------------------------------------------- the snapshot

        private static ConfigNode SavedTube(string deployed, string state)
        {
            var part = new ConfigNode("PART");
            part.AddValue("persistentId", Pid.ToString());
            ConfigNode m = part.AddNode("MODULE");
            m.AddValue("name", Tube);
            m.AddValue("IsDeployed", deployed);
            if (state != null) m.AddValue("state", state);
            m.AddValue("targetYTransFrame", "250");
            m.AddValue("targetXTransFrame", "200");
            m.AddValue("targetYRotFrame", "0");
            m.AddValue("targetXRotFrame", "190");
            return part;
        }

        // The module goes back to the saved frames only while docked and out; from any other state it
        // starts in the middle (FlexoTube.OnStart).
        [Theory]
        [InlineData("True", "Docked (docker)", true)]
        [InlineData("True", "Docked (dockee)", true)]
        [InlineData("True", "Docked (same vessel)", true)]
        [InlineData("True", "Acquire", false)]
        [InlineData("True", "Ready", false)]
        [InlineData("True", null, false)]
        [InlineData("False", "Docked (docker)", false)]
        public void TheSnapshot_HoldsTheHeadOnlyWhileDockedAndOut(string deployed, string state, bool held)
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(SavedTube(deployed, state));
            Assert.Equal(deployed == "True", b.animateGenericDeployed);
            Assert.Equal(held ? new[] { 50f, 0f, -200f, -10f } : new float[4], b.modPoseTargets.Select(t => t.Value));
        }

        // ------------------------------------------------------------- the ghost

        private static ConverterLoopPose At(float x, float degrees = 0f) => new ConverterLoopPose
        {
            pos = new Vector3(x, 0f, 0f), rot = TrajectoryMath.PureAngleAxis(degrees, new Vector3(0f, 0f, 1f)),
            scale = new Vector3(1f, 1f, 1f),
        };

        private static ModPoseGhostInfo Pose(int ordinal, params ConverterLoopPose[] samples) => new ModPoseGhostInfo
        {
            partPersistentId = Pid, ordinal = ordinal, unitsPerSecond = 120.0, backUnitsPerSecond = 60.0,
            clipRest = 200.0 / 401.0, clipPerUnit = 1.0 / 401.0, writtenValue = 0.0,
            clip = new List<ModClipTransform> { new ModClipTransform { samples = samples } },
        };

        private static GhostPlaybackState StateOf(DeployableGhostInfo tube, params ModPoseGhostInfo[] poses)
        {
            if (poses.Length == 2)
            {
                poses[0].partner = poses[1];
                poses[1].partner = poses[0];
            }
            return new GhostPlaybackState
            {
                vesselName = "Station",
                deployableInfos = new Dictionary<uint, DeployableGhostInfo> { { Pid, tube } },
                synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modPoses = poses.ToList() },
            };
        }

        [Fact]
        public void TheHead_StandsHalfwayBetweenItsTwoClips()
        {
            // One clip runs from -4 to 4 and turns 40 degrees, the other stands at 0 and turns the other way.
            ModPoseGhostInfo a = Pose(ShiftY, At(-4f, -20f), At(4f, 20f)), b = Pose(ShiftX, At(0f, 20f), At(0f, -20f));
            StateOf(new DeployableGhostInfo(), a, b);
            a.writtenValue = 200.0;
            b.writtenValue = 0.0;
            Assert.Equal(0.99, GhostPlaybackLogic.ModPoseClipPosition(a, 200.0), 6);
            Assert.Equal(0.01, GhostPlaybackLogic.ModPoseClipPosition(a, -200.0), 6);
            ConverterLoopPose pose = GhostPlaybackLogic.ModClipPairPose(a, 0);
            Assert.Equal(0.5 * (-4.0 + 8.0 * 0.99), pose.pos.x, 4);
            Assert.Equal((double)pose.pos.x, GhostPlaybackLogic.ModClipPairPose(b, 0).pos.x, 5);
            // 19.6 degrees of one and a tenth of a degree of the other: half of each.
            float turned = 2f * Mathf.Acos(Math.Abs(pose.rot.w)) * Mathf.Rad2Deg;
            Assert.InRange(turned, 9.6f, 10.1f);
        }

        // The mod's model writes some turns with the sign turned round, which is the same turn.
        [Fact]
        public void TwoClipsOfOppositeSign_StillBlendTheShortWay()
        {
            ConverterLoopPose flipped = At(0f, 10f);
            flipped.rot = new Quaternion(-flipped.rot.x, -flipped.rot.y, -flipped.rot.z, -flipped.rot.w);
            ModPoseGhostInfo a = Pose(TiltY, At(0f, 10f), At(0f, 10f)), b = Pose(TiltX, flipped, flipped);
            StateOf(new DeployableGhostInfo(), a, b);
            Assert.True(Math.Abs(Quaternion.Dot(GhostPlaybackLogic.ModClipPairPose(a, 0).rot, At(0f, 10f).rot)) > 0.9999f);
        }

        [Fact]
        public void ATransformOnlyOneClipMoves_StandsInTheOther()
        {
            ModPoseGhostInfo a = Pose(ShiftY, At(0f), At(8f)), b = Pose(ShiftX);
            b.clip.Clear();
            GhostVisualBuilder.JoinClipPair(a, b);
            Assert.Same(a.clip[0].t, Assert.Single(b.clip).t);
            Assert.Equal(8.0 * 200.0 / 401.0, Assert.Single(b.clip[0].samples).pos.x, 4);
            Assert.Single(a.clip);
        }

        [Fact]
        public void TheHead_RunsOutAtTwoFramesADrawnFrame_AndBackAtOne()
        {
            ModPoseGhostInfo a = Pose(ShiftY, At(0f), At(1f));
            GhostPlaybackLogic.SendModPose(a, 60.0, 100.0, snap: false);
            Assert.Equal(30.0, GhostPlaybackLogic.ModPoseValueAt(a, 100.25), 6);
            GhostPlaybackLogic.SendModPose(a, 0.0, 110.0, snap: false);
            Assert.Equal(45.0, GhostPlaybackLogic.ModPoseValueAt(a, 110.25), 6);
            Assert.Equal(0.0, GhostPlaybackLogic.ModPoseValueAt(a, 111.0), 6);
        }

        // The tube's own way out and in moves the same bones.
        [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, true, false)]
        [InlineData(false, true, false)]
        [InlineData(true, false, true)]
        public void TheHead_IsWrittenOnlyWhileTheTubeStandsOut(bool deployed, bool running, bool writes)
        {
            ModPoseGhostInfo a = Pose(ShiftY, At(0f), At(1f));
            a.writtenValue = 40.0;
            var tube = new DeployableGhostInfo { currentDeployed = deployed, transitionActive = running };
            Assert.Equal(writes, GhostPlaybackLogic.MayWriteModPose(StateOf(tube, a), a));
            Assert.Equal(writes ? 40.0 : 0.0, a.writtenValue);
            Assert.True(GhostPlaybackLogic.MayWriteModPose(new GhostPlaybackState(), new ModPoseGhostInfo()));
        }

        // The hose has bones the way out leaves alone, so nothing else would put them back.
        [Fact]
        public void TheBonesTheDeployClipLeavesAlone_AreTheOnesPutBackOnTheWayIn()
        {
            Transform head = Bone(), hose = Bone();
            ModPoseGhostInfo a = Pose(ShiftY);
            a.clip = new List<ModClipTransform> { new ModClipTransform { t = head }, new ModClipTransform { t = hose } };
            var deploy = new List<DeployableTransformState> { new DeployableTransformState { t = head } };
            Assert.Equal(1, Assert.Single(GhostPlaybackLogic.ClipPairOwnTransforms(a, deploy)));
            Assert.Equal(new[] { 0, 1 }, GhostPlaybackLogic.ClipPairOwnTransforms(a, null));
        }

        private static Transform Bone()
            => (Transform)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Transform));

        // On Retract the real head goes back twice as fast as after an undock, and the tube goes in as soon as
        // it stands in the middle.
        [Theory]
        [InlineData(120.0)]
        [InlineData(60.0)]
        [InlineData(290.0)]
        public void TheHeadKeepsUpWithTheRecordedWayBack(double framesPerSecond)
        {
            ModPoseGhostInfo a = Pose(ShiftY, At(0f), At(1f)), b = Pose(ShiftX, At(0f), At(1f));
            GhostPlaybackState state = StateOf(new DeployableGhostInfo { currentDeployed = true }, a, b);
            void Set(double at, float value) => GhostPlaybackLogic.ApplyModPoseEvent(state, new PartEvent
            {
                ut = at, partPersistentId = Pid, eventType = PartEventType.ModulePoseSet, value = value, moduleIndex = ShiftY,
            }, 0.0);
            Set(50.0, 190f);
            double ut = 100.0;
            for (float value = 180f; value >= 0f; value -= 10f) Set(ut += 10.0 / framesPerSecond, value);
            Assert.InRange(GhostPlaybackLogic.ModPoseValueAt(a, ut), 0.0, 10.01);
            Assert.Equal(0.0, GhostPlaybackLogic.ModPoseValueAt(a, ut + 0.2), 6);
        }

        // ------------------------------------------------------------- the table and the sweep

        [Fact]
        public void TheAxesArePairedBothWays_AndEveryMemberIsWatchedForAnUpdate()
        {
            Assert.All(Enumerable.Range(0, 4), i => Assert.Equal(i, Axes[Axes[i].partner].partner));
            Assert.Equal(new[] { "TranslateYAxis", "TranslateXAxis", "RotateYAxis", "RotateXAxis" }, Axes.Select(a => a.clipName));
            List<string> members = ModPartModuleTable.MembersOf(Tube);
            foreach (string name in new[] { "IsDeployed", "moving", "state", "targetYTransFrame", "lastXRotFrame" })
                Assert.Contains(name, members);
        }

        [Fact]
        public void TheParitySweep_PressesTheTubeOut_AndHasNoCaseForItsHead()
        {
            var excluded = new List<KeyValuePair<PartParityStateModule, string>>();
            var part = new PartParityStatePart { Name = "dmFlexoTube" };
            part.Modules.Add(new PartParityStateModule { Index = 0, Name = Tube, Config = new ConfigNode("MODULE") });
            Assert.Empty(PartParityPoseRules.Enumerate(part, excluded));
            Assert.Equal(PartParityStateRules.ExcludeNoControl, Assert.Single(excluded).Value);
            Assert.True(ModPartModuleTable.TryGetRow(Tube, ModPartStateFamily.Deploy, out ModPartModuleRow row));
            Assert.Equal(("Deploy", "Extend", 0f), (row.pressEvent, row.clipName, row.StowedTime));
        }
    }
}
