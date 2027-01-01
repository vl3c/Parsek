using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A part with several recorded deploy modules (todo SECOND-ANIMATION-OF-A-PART): an event
    /// moves its own module's clip, the end-marked window goes by module, the saved state of each
    /// module is applied, and a transform two clips carry follows the layer rule.
    /// Headless: the clips carry no live transform, so poses are read through the pure functions.
    /// </summary>
    [Collection("Sequential")]
    public class DeployClipsTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const DeployPoseChannels Scale = DeployPoseChannels.Scale;

        public DeployClipsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static DeployableGhostInfo Clip(int moduleIndex, float seconds, int layer = 1)
        {
            var info = new DeployableGhostInfo
            {
                partPersistentId = Pid, transforms = new List<DeployableTransformState>(),
                clipLengthSeconds = seconds, moduleIndex = moduleIndex, clipLayer = layer,
            };
            GhostPlaybackLogic.StampEndMarkedMotion(info, 1f, 1f, 1f);
            return info;
        }

        private static GhostPlaybackState Group(params DeployableGhostInfo[] clips)
        {
            var all = new List<DeployableGhostInfo>(clips);
            foreach (DeployableGhostInfo clip in clips) clip.clips = all;
            return new GhostPlaybackState
            {
                deployableInfos = new Dictionary<uint, DeployableGhostInfo> { [Pid] = clips[0] },
            };
        }

        private static PartEvent Evt(double ut, bool deployed, int midx) => new PartEvent
        {
            ut = ut, partPersistentId = Pid, moduleIndex = midx,
            eventType = deployed ? PartEventType.DeployableExtended : PartEventType.DeployableRetracted,
        };

        private static Recording Rec(params PartEvent[] events)
        {
            var rec = new Recording { RecordingId = "clips", ExplicitStartUT = 0.0, ExplicitEndUT = 1000.0 };
            rec.PartEvents.AddRange(events);
            return rec;
        }

        // ------------------------------------------------------------- which clip an event moves

        [Fact]
        public void APartWithOneModule_AnswersToAnyIndex()
        {
            var info = Clip(-1, 2f);
            Assert.Same(info, GhostPlaybackLogic.SelectDeployableClip(info, 0));
            Assert.Same(info, GhostPlaybackLogic.SelectDeployableClip(info, 7));
            Assert.Null(GhostPlaybackLogic.SelectDeployableClip(null, 0));
        }

        [Fact]
        public void AnEvent_MovesTheClipOfItsModuleOnly()
        {
            DeployableGhostInfo door1 = Clip(4, 3.33f), door2 = Clip(5, 3.33f);
            GhostPlaybackState state = Group(door1, door2);

            GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state, Evt(100.0, true, 5), true, immediate: false);
            Assert.False(door1.transitionActive || door1.currentDeployed);
            Assert.True(door2.transitionActive && door2.currentDeployed);

            // A module whose clip was not built moves no sibling.
            Assert.Equal(GhostPartEventOutcome.NoInfoForPart,
                GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state, Evt(101.0, true, 6), true, immediate: false));
            Assert.False(door1.transitionActive);
        }

        // An airbag fills in the clip's own time and empties four times slower, also when it is
        // turned round halfway.
        [Fact]
        public void AStartMarkedClip_FoldsAtItsOwnSpeed()
        {
            var info = new DeployableGhostInfo
            {
                partPersistentId = Pid, transforms = new List<DeployableTransformState>(),
                clipLengthSeconds = 2f, retractClipSeconds = 8f, moduleIndex = 3,
            };
            GhostPlaybackState state = Group(info);

            GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state, Evt(100.0, true, 3), true, immediate: false);
            Assert.Equal(0.5, (double)GhostPlaybackLogic.ActiveTransitionFractionAt(info, 101.0, out _), 3);
            GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state, Evt(101.0, false, 3), false, immediate: false);
            Assert.Equal(0.25, (double)GhostPlaybackLogic.ActiveTransitionFractionAt(info, 103.0, out bool done), 3);
            Assert.False(done);
            GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state, Evt(103.0, true, 3), true, immediate: false);
            Assert.Equal(0.25, (double)info.transitionStartFraction, 3);
            Assert.Equal(0.75, (double)GhostPlaybackLogic.ActiveTransitionFractionAt(info, 104.0, out _), 3);
        }

        [Fact]
        public void AClipWithoutAFoldSpeed_FoldsAsFastAsItOpens()
        {
            DeployableGhostInfo info = Clip(3, 2f);
            info.transitionTargetFraction = 0f;
            Assert.Equal(2f, GhostPlaybackLogic.MotionClipSeconds(info));
            Assert.Equal(0.25f, ModPartModuleTable.RowsOf("ModuleAirbag")[0].retractSpeed);
            Assert.All(ModPartModuleTable.Rows.Where(r => r.moduleName != "ModuleAirbag"), r => Assert.Equal(1f, r.retractSpeed));
        }

        // ------------------------------------------------------------- the end-marked window

        [Fact]
        public void TheFloor_IsTheModulesOwnPreviousEvent()
        {
            var events = new List<PartEvent> { Evt(50.0, false, 4), Evt(100.0, true, 4), Evt(101.0, true, 5) };
            List<EndMarkedDeployEntry> schedule = GhostPlaybackLogic.BuildEndMarkedDeploySchedule(events);
            Assert.Equal(50.0, schedule[1].moduleFloorUT);
            Assert.True(double.IsNaN(schedule[2].moduleFloorUT));
            // A part with one clip keeps the per-part floor.
            Assert.Equal(100.0, GhostPlaybackLogic.FindEndMarkedFloorUT(schedule, events[2], true));
            Assert.True(double.IsNaN(GhostPlaybackLogic.FindEndMarkedFloorUT(schedule, events[2], true, perModule: true)));
        }

        // Two doors that open a second apart move at the same time, each over its own window.
        [Fact]
        public void TheLookAhead_ArmsBothClips_EachOverItsOwnMotion()
        {
            DeployableGhostInfo door1 = Clip(4, 1f), door2 = Clip(5, 4f);
            GhostPlaybackState state = Group(door1, door2);
            Recording rec = Rec(Evt(100.0, true, 4), Evt(101.0, true, 5));

            Assert.Equal(4.0, GhostPlaybackLogic.ComputeEndMarkedHorizonSeconds(state.deployableInfos), 6);
            GhostPlaybackLogic.ArmUpcomingEndMarkedDeployMotions(0, state, rec, 97.5);
            Assert.False(door1.transitionActive);
            Assert.True(door2.transitionActive);
            Assert.Equal(97.0, door2.transitionStartUT, 6);
            GhostPlaybackLogic.ArmUpcomingEndMarkedDeployMotions(0, state, rec, 99.5);
            Assert.True(door1.transitionActive);
            Assert.Equal(99.0, door1.transitionStartUT, 6);
            Assert.Equal(97.0, door2.transitionStartUT, 6);
        }

        [Fact]
        public void ALoopReset_ClearsEveryClip()
        {
            DeployableGhostInfo a = Clip(4, 1f), b = Clip(5, 1f);
            GhostPlaybackState state = Group(a, b);
            GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state, Evt(10.0, true, 5), true, immediate: false);
            b.poseReleasedUT = 5.0;
            GhostPlaybackLogic.ClearActiveDeployableTransitions(state);
            Assert.False(b.transitionActive);
            Assert.True(double.IsNaN(b.transitionEventUT) && double.IsNaN(b.poseReleasedUT));
        }

        // ------------------------------------------------------------- the saved state

        private static ConfigNode Part(params (string name, string key, string value)[] modules)
        {
            var node = new ConfigNode("PART");
            foreach (var m in modules)
            {
                ConfigNode module = node.AddNode("MODULE");
                module.AddValue("name", m.name);
                if (m.key != null) module.AddValue(m.key, m.value);
                if (m.key == "animTime") module.AddValue("animSwitch", "True");
            }
            return node;
        }

        [Fact]
        public void TheSnapshot_KeepsEachModulesOwnState()
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(Part(
                ("ModuleCommand", null, null), ("ModuleAnimateGeneric", "animTime", "0"),
                ("ModuleDependantAnimation", "animTime", "1"), ("ModuleAnimateGeneric", "animTime", "0.5")));
            Assert.Equal(new[] { new KeyValuePair<int, bool>(1, false), new KeyValuePair<int, bool>(2, true) },
                b.deployModuleStates);
            Assert.Equal(false, b.animateGenericDeployed);
        }

        [Fact]
        public void TheSnapshot_OfAPartWithOneClip_OrADedicatedHandler_KeepsNoModuleList()
        {
            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(
                Part(("ModuleAnimateGeneric", "animTime", "1"))).deployModuleStates);
            Assert.Null(GhostVisualBuilder.TryParseSnapshotPartBaseline(Part(
                ("ModuleAnimationGroup", "isDeployed", "True"), ("ModuleAnimateGeneric", "animTime", "1"),
                ("ModuleAnimateGeneric", "animTime", "0"))).deployModuleStates);
        }

        [Fact]
        public void TheSnapshot_KeepsATableModulesState_BesideAStockAnimation()
        {
            // The table module stands for the part: a ghost with one clip has that one.
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(Part(
                ("ModuleAnimateGeneric", "animTime", "1"), ("ModuleDeployableHabitat", "Deployed", "False")));
            Assert.Equal(false, b.animateGenericDeployed);
            Assert.Equal(new[] { new KeyValuePair<int, bool>(0, true), new KeyValuePair<int, bool>(1, false) },
                b.deployModuleStates);
        }

        [Fact]
        public void TheSnapshot_KeepsEachTableModulesState()
        {
            SnapshotPartBaseline b = GhostVisualBuilder.TryParseSnapshotPartBaseline(Part(
                ("ModuleDeployableHabitat", "Deployed", "False"), ("ModuleCurvedSolarPanel", "SavedState", "EXTENDED")));
            Assert.Equal(new[] { new KeyValuePair<int, bool>(0, false), new KeyValuePair<int, bool>(1, true) },
                b.deployModuleStates);
            Assert.Equal(false, b.animateGenericDeployed);
        }

        [Fact]
        public void TheBaseline_PosesEachClipFromItsOwnModule()
        {
            DeployableGhostInfo arm = Clip(1, 0.33f, 2), tube = Clip(2, 3.33f);
            GhostPlaybackState state = Group(arm, tube);
            state.snapshotBaselines = new Dictionary<uint, SnapshotPartBaseline>
            {
                [Pid] = new SnapshotPartBaseline
                {
                    animateGenericDeployed = false,
                    deployModuleStates = new List<KeyValuePair<int, bool>>
                    {
                        new KeyValuePair<int, bool>(1, false), new KeyValuePair<int, bool>(2, true),
                    },
                },
            };
            GhostPlaybackLogic.ApplySnapshotBaselines(state);
            Assert.False(arm.currentDeployed);
            Assert.True(tube.currentDeployed);
        }

        // ------------------------------------------------------------- a transform two clips carry

        private static Transform FakeTransform()
            => (Transform)FormatterServices.GetUninitializedObject(typeof(Transform));

        private static DeployableTransformState Ts(Transform t, float stowedZ, float deployedZ, float deployedX = 0f)
            => new DeployableTransformState
            {
                t = t, stowedRot = Quaternion.identity, deployedRot = Quaternion.identity,
                deployedPos = new Vector3(deployedX, 0f, 0f),
                stowedScale = new Vector3(1f, 1f, stowedZ), deployedScale = new Vector3(1f, 1f, deployedZ),
            };

        /// <summary>The extendable tube: the arm clip on layer 2 and the tube clip on layer 1 scale one box.</summary>
        private static GhostPlaybackState Tube(out DeployableGhostInfo arm, out DeployableGhostInfo tube, int armLayer = 2)
        {
            Transform box = FakeTransform();
            arm = Clip(1, 0.33f, armLayer);
            arm.transforms.Add(Ts(FakeTransform(), 1f, 1f, 0.5f));
            arm.transforms.Add(Ts(box, 0.057f, 0.089f));
            tube = Clip(2, 3.33f);
            tube.transforms.Add(Ts(box, 1f, 0.089f));
            GhostPlaybackState state = Group(arm, tube);
            state.parachuteGrowthFloorUT = 0.0;
            GhostPlaybackLogic.BindSharedDeployTransforms(arm.clips);
            return state;
        }

        private static float BoxScale(DeployableGhostInfo clip)
        {
            DeploySharedTransform s = Assert.Single(clip.sharedPoses);
            int winner = GhostPlaybackLogic.PickSharedChannelClip(clip.clips, s.clips, Scale);
            GhostPlaybackLogic.PoseOfSharedClip(clip.clips, s.clips[winner], out _, out _, out Vector3 scale);
            return scale.z;
        }

        /// <summary>One whole recorded motion, as the walk and the per-frame drive run it.</summary>
        private static void Move(GhostPlaybackState state, DeployableGhostInfo clip, double ut, bool deployed)
        {
            clip.transitionActive = true;
            clip.transitionTargetFraction = deployed ? 1f : 0f;
            clip.transitionEventUT = ut;
            clip.transitionStartUT = ut - clip.clipLengthSeconds;
            GhostPlaybackLogic.ReleaseSameLayerClips(state, clip, clip.transitionStartUT, ut);
            clip.deployFraction = clip.transitionTargetFraction;
            GhostPlaybackLogic.EndDeployClipMotion(state, clip);
            clip.transitionActive = false;
        }

        // MKS's wide leg: one button turns the leg one way, a second turns it the other way, both on one
        // layer. Of two clips that stand still the one that is out poses the leg, whichever module it is.
        [Theory]
        [InlineData(true, false, 0.5f)]
        [InlineData(false, true, 2f)]
        [InlineData(true, true, 2f)]
        [InlineData(false, false, 1f)]
        public void OfTwoClipsAtRestOnOneLayer_TheOneThatIsOutPosesTheTransform(bool firstOut, bool secondOut, float scale)
        {
            Transform leg = FakeTransform();
            DeployableGhostInfo cw = Clip(0, 2f), ccw = Clip(1, 2f);
            cw.transforms.Add(Ts(leg, 1f, 0.5f));
            ccw.transforms.Add(Ts(leg, 1f, 2f));
            GhostPlaybackState state = Group(cw, ccw);
            state.parachuteGrowthFloorUT = 0.0;
            GhostPlaybackLogic.BindSharedDeployTransforms(cw.clips);
            foreach (var (clip, isOut) in new[] { (cw, firstOut), (ccw, secondOut) })
            {
                clip.currentDeployed = isOut;
                clip.deployFraction = isOut ? 1f : 0f;
                clip.poseReleasedUT = double.NaN;
            }
            Assert.Equal((double)scale, BoxScale(cw), 4);

            // A press takes the leg over, out or in.
            Move(state, cw, 100.0, !firstOut);
            cw.currentDeployed = !firstOut;
            Assert.Equal(firstOut ? 1.0 : 0.5, BoxScale(cw), 4);
        }

        [Fact]
        public void Binding_FindsTheSharedTransform_AndLeavesTheRestAlone()
        {
            Tube(out DeployableGhostInfo arm, out DeployableGhostInfo tube);
            Assert.Equal(new[] { false, true }, arm.sharedTransforms);
            Assert.Equal(new[] { true }, tube.sharedTransforms);
            Assert.Equal(new[] { Scale, Scale }, arm.sharedPoses[0].clips.Select(c => c.moves));

            // Two doors on separate bones share nothing and pay nothing.
            DeployableGhostInfo a = Clip(4, 1f), b = Clip(5, 1f);
            a.transforms.Add(Ts(FakeTransform(), 1f, 2f));
            b.transforms.Add(Ts(FakeTransform(), 1f, 2f));
            Group(a, b);
            GhostPlaybackLogic.BindSharedDeployTransforms(a.clips);
            Assert.Null(a.sharedPoses);
            Assert.Null(a.sharedTransforms);
        }

        // After a load stock holds both clips, and the higher layer covers the lower one, also
        // while the lower one moves.
        [Fact]
        public void AsLoaded_TheHigherLayerPosesTheBox()
        {
            Tube(out DeployableGhostInfo arm, out DeployableGhostInfo tube);
            Assert.Equal(0.057f, BoxScale(arm), 0.0001f);
            tube.transitionActive = true;
            tube.transitionStartUT = 10.0;
            Assert.Equal(0.057f, BoxScale(arm), 0.0001f);
        }

        [Fact]
        public void OnceTheHigherLayerHasMoved_TheTubeShowsItsOwnMotion_InAnyOrder()
        {
            GhostPlaybackState state = Tube(out DeployableGhostInfo arm, out DeployableGhostInfo tube);
            Move(state, arm, 10.0, true);
            Assert.Equal(1f, BoxScale(arm), 0.0001f);       // released: the tube's held pose shows
            arm.transitionActive = true;
            Assert.Equal(0.089f, BoxScale(arm), 0.0001f);   // while the arm moves it covers the tube again
            arm.transitionActive = false;
            Move(state, tube, 30.0, true);
            Assert.Equal(0.089f, BoxScale(arm), 0.0001f);   // retracted
            tube.deployFraction = 0f;
            Assert.Equal(1f, BoxScale(arm), 0.0001f);       // extended

            // The same end when one step consumed both motions in the other order.
            state = Tube(out arm, out tube);
            Move(state, tube, 30.0, false);
            Move(state, arm, 10.0, true);
            Assert.Equal(1f, BoxScale(arm), 0.0001f);
        }

        [Fact]
        public void WhenNoneHolds_TheLastMotionStands()
        {
            GhostPlaybackState state = Tube(out DeployableGhostInfo arm, out DeployableGhostInfo tube);
            Move(state, tube, 30.0, true);
            Move(state, arm, 40.0, false);
            Assert.Equal(40.0, arm.poseReleasedUT);
            Assert.Equal(30.0, tube.poseReleasedUT);
            Assert.Equal(0.057f, BoxScale(arm), 0.0001f);
        }

        [Fact]
        public void AMotion_StopsTheOtherClipsOfItsLayer()
        {
            GhostPlaybackState state = Tube(out DeployableGhostInfo arm, out DeployableGhostInfo tube, armLayer: 1);
            Move(state, arm, 10.0, true);
            Assert.True(tube.poseReleasedUT < 10.0);
            Assert.Equal(0.089f, BoxScale(arm), 0.0001f);

            state = Tube(out arm, out tube);
            Move(state, arm, 10.0, true);
            Assert.True(double.IsNaN(tube.poseReleasedUT));
        }

        private static void Replay(GhostPlaybackState state, DeployableGhostInfo clip, double ut, bool deployed)
            => GhostPlaybackLogic.ApplyEndMarkedDeployEvent(state, clip,
                new PartEvent { ut = ut, partPersistentId = clip.partPersistentId, moduleIndex = clip.moduleIndex },
                deployed);

        // Entering watch walks the events again over a ghost that already has their end poses.
        [Fact]
        public void ARestartedWalk_OverPosesAlreadyReached_ReleasesTheClipsAgain()
        {
            GhostPlaybackState state = Tube(out DeployableGhostInfo arm, out DeployableGhostInfo tube);
            Move(state, arm, 10.0, true);
            Move(state, tube, 30.0, true);
            Assert.Equal(0.089f, BoxScale(arm), 0.0001f);
            GhostPlaybackLogic.RestoreDeployClipHolds(state);
            Replay(state, arm, 10.0, true);
            Replay(state, tube, 30.0, true);
            Assert.Equal(10.0, arm.poseReleasedUT);
            Assert.Equal(30.0, tube.poseReleasedUT);
            Move(state, tube, 50.0, false);
            Assert.Equal(1f, BoxScale(arm), 0.0001f);
        }

        // The look-ahead arms the first event's motion before the walk that starts over at it.
        [Fact]
        public void AMotionArmedAheadOfTheFirstEvent_KeepsTheOtherClipOfItsLayerReleased()
        {
            GhostPlaybackState state = Tube(out DeployableGhostInfo arm, out DeployableGhostInfo tube, armLayer: 1);
            arm.transitionActive = true;
            arm.transitionTargetFraction = 1f;
            arm.transitionStartUT = 99.67;
            arm.transitionEventUT = 100.0;
            GhostPlaybackLogic.ReleaseSameLayerClips(state, arm, 99.67, 100.0);
            GhostPlaybackLogic.RestoreDeployClipHolds(state);
            Replay(state, arm, 100.0, true);
            Assert.Equal(99.67, tube.poseReleasedUT);
        }

        // A seed at the recording's start says how the craft stood; nothing moved then.
        [Fact]
        public void AStartSeed_ReleasesNothing_AndARestartedWalkHoldsAgain()
        {
            GhostPlaybackState state = Tube(out DeployableGhostInfo arm, out _);
            state.parachuteGrowthFloorUT = 10.0;
            Move(state, arm, 10.0, true);
            Assert.True(double.IsNaN(arm.poseReleasedUT));
            Move(state, arm, 11.0, false);
            Assert.Equal(11.0, arm.poseReleasedUT);
            GhostPlaybackLogic.RestoreDeployClipHolds(state);
            Assert.True(double.IsNaN(arm.poseReleasedUT));
        }

        // ------------------------------------------------------------- a clip nothing holds after a load

        /// <summary>A launch tower's arm: its button's clip and, later in module order, the staged copy.</summary>
        private static GhostPlaybackState Arm(
            out DeployableGhostInfo button, out DeployableGhostInfo staged, int buttonLayer = 1)
        {
            Transform hinge = FakeTransform();
            button = Clip(2, 5f, buttonLayer);
            button.transforms.Add(Ts(hinge, 1f, 3f));
            staged = new DeployableGhostInfo
            {
                partPersistentId = Pid, transforms = new List<DeployableTransformState> { Ts(hinge, 2f, 4f) },
                clipLengthSeconds = 1f, moduleIndex = 3, clipLayer = 1, notHeldOnLoad = true, startSeedSnaps = true,
            };
            GhostPlaybackState state = Group(button, staged);
            state.parachuteGrowthFloorUT = 10.0;
            GhostPlaybackLogic.BindSharedDeployTransforms(button.clips);
            GhostPlaybackLogic.RestDeployClipHolds(button.clips);
            return state;
        }

        private static float ArmScale(DeployableGhostInfo clip) => BoxScale(clip);

        [Fact]
        public void AStagedCopyAtRest_LeavesTheArmWhereItsButtonPutIt()
        {
            GhostPlaybackState state = Arm(out DeployableGhostInfo button, out DeployableGhostInfo staged);
            Assert.Equal(1f, ArmScale(button), 0.0001f);
            button.currentDeployed = true;
            button.deployFraction = 1f;
            GhostPlaybackLogic.RestoreDeployClipHolds(state);
            Assert.Equal(3f, ArmScale(button), 0.0001f);
            Assert.True(staged.poseReleasedUT < button.poseReleasedUT || double.IsNaN(button.poseReleasedUT));
        }

        [Theory]
        [InlineData(1, 4f)]     // the same layer: playing the copy stopped the button's clip
        [InlineData(0, 1f)]     // another layer: the button's clip holds, and the copy ended
        public void AStagedCopyPlayedBeforeTheStart_FollowsTheLayerRule(int buttonLayer, float expected)
        {
            GhostPlaybackState state = Arm(out DeployableGhostInfo button, out DeployableGhostInfo staged, buttonLayer);
            staged.currentDeployed = true;
            staged.deployFraction = 1f;
            GhostPlaybackLogic.RestoreDeployClipHolds(state);
            Assert.Equal(expected, ArmScale(button), 0.0001f);
            // A button pressed later shows, in either case.
            Move(state, button, 50.0, true);
            Assert.Equal(3f, ArmScale(button), 0.0001f);
        }

        [Fact]
        public void AStagedCopyThatPlays_StopsTheButtonsClipOfItsLayer_AndKeepsItsOwnEnd()
        {
            GhostPlaybackState state = Arm(out DeployableGhostInfo button, out DeployableGhostInfo staged);
            GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state, Evt(100.0, true, 3), true, immediate: false);
            Assert.True(staged.transitionActive);
            Assert.Equal(100.0, button.poseReleasedUT);
            staged.deployFraction = 1f;
            GhostPlaybackLogic.EndDeployClipMotion(state, staged);
            staged.transitionActive = false;
            Assert.Equal(101.0, staged.poseReleasedUT);
            Assert.Equal(4f, ArmScale(button), 0.0001f);

            // A walk that starts over consumes the event with the end pose already shown.
            GhostPlaybackLogic.RestoreDeployClipHolds(state);
            GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state, Evt(100.0, true, 3), true, immediate: false);
            Assert.False(staged.transitionActive);
            Assert.Equal(4f, ArmScale(button), 0.0001f);
            // And a repeat of it after the button moved the arm plays nothing.
            Move(state, button, 200.0, true);
            GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state, Evt(300.0, true, 3), true, immediate: false);
            Assert.Equal(3f, ArmScale(button), 0.0001f);
        }

        // The seed names the staged clip; the part's first clip is the button's.
        [Fact]
        public void AStartSeedOfTheStagedCopy_IsAStateNotAMotion()
        {
            GhostPlaybackState state = Arm(out _, out _);
            Assert.True(GhostPlaybackLogic.IsDeployStartSeed(state, Evt(10.0, true, 3), 10.0));
            Assert.False(GhostPlaybackLogic.IsDeployStartSeed(state, Evt(10.0, true, 2), 10.0));
            Assert.False(GhostPlaybackLogic.IsDeployStartSeed(state, Evt(11.0, true, 3), 10.0));
        }

        [Fact]
        public void OnlyTheOneShotModules_LeaveTheirClipUnheld()
            => Assert.Equal(
                new[]
                {
                    "BDAnimDecAnchor", "BDAnimatedDec", "ModuleAnimatedAnchoredDecoupler", "ModuleAnimatedDecoupler",
                    "ModuleStagedAnimation", "USDecouple",
                },
                ModPartModuleTable.Rows.Where(r => r.clipStartsState).Select(r => r.moduleName)
                    .OrderBy(n => n, StringComparer.Ordinal));

        // A FASA shroud is modelled at a hundredth.
        [Fact]
        public void AModelBuiltInCentimetres_IsNotCollapsed()
        {
            Assert.False(GhostVisualBuilder.IsCollapsedScale(new Vector3(0.01f, 0.01f, 0.01f)));
            Assert.True(GhostVisualBuilder.IsCollapsedScale(new Vector3(0f, 0f, 0f)));
        }

        [Fact]
        public void EachChannel_FollowsTheClipThatMovesIt()
        {
            Transform t = FakeTransform();
            DeployableGhostInfo turns = Clip(1, 1f, 2), slides = Clip(2, 1f);
            var ts = Ts(t, 1f, 1f);
            ts.deployedRot = new Quaternion(0f, 0.7071068f, 0f, 0.7071068f);
            turns.transforms.Add(ts);
            slides.transforms.Add(Ts(t, 1f, 1f, 0.5f));
            Group(turns, slides);
            GhostPlaybackLogic.BindSharedDeployTransforms(turns.clips);
            List<DeploySharedClip> clips = turns.sharedPoses[0].clips;
            Assert.Equal(1, GhostPlaybackLogic.PickSharedChannelClip(turns.clips, clips, DeployPoseChannels.Position));
            Assert.Equal(0, GhostPlaybackLogic.PickSharedChannelClip(turns.clips, clips, DeployPoseChannels.Rotation));
            Assert.Equal(0, GhostPlaybackLogic.PickSharedChannelClip(turns.clips, clips, Scale));
        }

        // ------------------------------------------------------------- a surface beside a clip

        // Stock writes a surface's transform every physics step and an enabled clip writes over it: as
        // loaded the fold poses the elevon, and once the fold has moved and released, the elevon turns.
        [Theory]
        [InlineData(1, 2)]
        [InlineData(2, 1)]
        public void ASurface_PosesASharedTransform_OnlyWhileNoClipHoldsIt(int foldIndex, int surfaceIndex)
        {
            Transform t = FakeTransform();
            DeployableGhostInfo fold = Clip(foldIndex, 1f, 0), surface = Clip(surfaceIndex, 1f, 0);
            surface.surfaceComposition = SurfaceDeflectionComposition.Fixed;
            fold.transforms.Add(Ts(t, 1f, 2f));
            surface.transforms.Add(Ts(t, 1f, 3f));
            GhostPlaybackState state = foldIndex < surfaceIndex ? Group(fold, surface) : Group(surface, fold);
            GhostPlaybackLogic.BindSharedDeployTransforms(fold.clips);

            Move(state, surface, 100.0, true);
            Assert.True(double.IsNaN(fold.poseReleasedUT));
            Assert.True(double.IsNaN(surface.poseReleasedUT));
            Assert.Equal(1f, BoxScale(fold));

            Move(state, fold, 200.0, true);
            Assert.Equal(200.0, fold.poseReleasedUT);
            Assert.True(double.IsNaN(surface.poseReleasedUT));
            Assert.Equal(3f, BoxScale(fold));

            GhostPlaybackLogic.RestoreDeployClipHolds(state);
            GhostPlaybackLogic.ReplayEndedDeployClipMotion(state, surface, 100.0);
            Assert.True(double.IsNaN(surface.poseReleasedUT));
            Assert.Equal(2f, BoxScale(fold));
        }

        // ------------------------------------------------------------- an engine clip beside a deploy clip

        /// <summary>Critter Crawler: the walker's fold (module 4) and the hatch over its engines (module 9).</summary>
        private static GhostPlaybackState Crawler(out DeployableGhostInfo fold, out DeployableGhostInfo hatch)
        {
            fold = new DeployableGhostInfo
            {
                partPersistentId = Pid, transforms = new List<DeployableTransformState>(), clipLengthSeconds = 3f,
            };
            hatch = new DeployableGhostInfo
            {
                partPersistentId = Pid, transforms = new List<DeployableTransformState>(), clipLengthSeconds = 2f,
                engineClip = EngineClipLink.AnyEngine,
            };
            GhostPlaybackLogic.JoinClips(fold, 4, hatch, 9);
            return new GhostPlaybackState { deployableInfos = new Dictionary<uint, DeployableGhostInfo> { [Pid] = fold } };
        }

        [Fact]
        public void TheEngineEvents_MoveTheHatch_AndTheDeployEventsTheFold()
        {
            GhostPlaybackState state = Crawler(out DeployableGhostInfo fold, out DeployableGhostInfo hatch);
            PartEvent Engine(double ut, PartEventType type) => new PartEvent
            {
                ut = ut, partPersistentId = Pid, moduleIndex = 0, eventType = type, value = 1f,
            };

            GhostPlaybackLogic.ApplyEngineLinkedMods(state, Engine(100.0, PartEventType.EngineIgnited), 0.0);
            Assert.True(hatch.currentDeployed && hatch.transitionActive);
            Assert.False(fold.currentDeployed || fold.transitionActive);
            GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state, Evt(110.0, true, 4), true, immediate: false);
            Assert.True(fold.currentDeployed);
            GhostPlaybackLogic.ApplyEngineLinkedMods(state, Engine(120.0, PartEventType.EngineShutdown), 0.0);
            Assert.False(hatch.currentDeployed);
            Assert.True(fold.currentDeployed);

            GhostPlaybackLogic.ApplyEngineLinkedMods(state, Engine(130.0, PartEventType.EngineIgnited), 0.0);
            Assert.NotEqual(0, hatch.engineRunMask);
            GhostPlaybackLogic.ResetModPartMotion(state);
            Assert.Equal(0, hatch.engineRunMask);
        }

        [Fact]
        public void TheSavedFold_StartsTheFoldNotTheHatch()
        {
            GhostPlaybackState state = Crawler(out DeployableGhostInfo fold, out DeployableGhostInfo hatch);
            state.snapshotBaselines = new Dictionary<uint, SnapshotPartBaseline>
            {
                [Pid] = new SnapshotPartBaseline { animateGenericDeployed = true },
            };
            GhostPlaybackLogic.ApplySnapshotBaselines(state);
            Assert.True(fold.currentDeployed);
            Assert.False(hatch.currentDeployed);
            Assert.Same(hatch, GhostPlaybackLogic.EngineClipOf(fold));
            // One clip answers to any index; a part whose clips follow no engine keeps index 0.
            Assert.Equal(0, GhostPlaybackLogic.SavedDeployClipIndex(Group(Clip(3, 1f), Clip(5, 1f)), Pid));
            Assert.Null(GhostPlaybackLogic.EngineClipOf(Clip(3, 1f)));
            Assert.Null(GhostPlaybackLogic.EngineClipOf(null));
        }

        // ------------------------------------------------------------- a clip stock stops at start

        private static GhostVisualBuilder.ClipStart Sets(int animation, string clip)
            => new GhostVisualBuilder.ClipStart { animation = animation, clip = clip };

        private static GhostVisualBuilder.ClipStart Folds(int animation, string clip)
            => new GhostVisualBuilder.ClipStart { animation = animation, clip = clip, stopsItself = true };

        private static GhostVisualBuilder.ClipStart Light(int animation)
            => new GhostVisualBuilder.ClipStart { animation = animation, clip = "light", stopsAll = true };

        [Fact]
        public void ALaterLightOnTheSameAnimation_StopsTheClipsBeforeIt_AndNoneAfter()
        {
            // Ven's shielded docking port: the stock door, his light, his bumper.
            var port = new[] { Sets(0, "door"), Light(0), Sets(0, "bumper") };
            Assert.True(GhostVisualBuilder.IsClipStoppedAtStart(port, "door"));
            Assert.False(GhostVisualBuilder.IsClipStoppedAtStart(port, "bumper"));
        }

        [Fact]
        public void AnotherAnimationsLight_AMissingOne_AndASecondModuleOfTheClip_StopNothing()
        {
            Assert.False(GhostVisualBuilder.IsClipStoppedAtStart(new[] { Sets(0, "door"), Light(1) }, "door"));
            Assert.False(GhostVisualBuilder.IsClipStoppedAtStart(new[] { Sets(0, "door"), Light(-1) }, "door"));
            Assert.False(GhostVisualBuilder.IsClipStoppedAtStart(new[] { Sets(-1, "door"), Light(-1) }, "door"));
            Assert.False(GhostVisualBuilder.IsClipStoppedAtStart(
                new[] { Sets(0, "door"), Light(0), Sets(0, "door") }, "door"));
            Assert.False(GhostVisualBuilder.IsClipStoppedAtStart(new[] { Light(0), Sets(0, "door") }, "door"));
            Assert.False(GhostVisualBuilder.IsClipStoppedAtStart(null, "door"));
        }

        [Fact]
        public void AFoldedDeployable_StopsItsOwnClip_AndNoOther()
        {
            // The Reflectron GX-128 dish: stock's startFSM enables the clip at 0 and stops it at once.
            Assert.True(GhostVisualBuilder.IsClipStoppedAtStart(new[] { Folds(0, "unfold") }, "unfold"));
            var part = new[] { Sets(0, "door"), Folds(0, "unfold"), Sets(0, "hatch") };
            Assert.True(GhostVisualBuilder.IsClipStoppedAtStart(part, "unfold"));
            Assert.False(GhostVisualBuilder.IsClipStoppedAtStart(part, "door"));
            Assert.False(GhostVisualBuilder.IsClipStoppedAtStart(part, "hatch"));
            // A clip the model lacks, and one a later module enables again.
            Assert.False(GhostVisualBuilder.IsClipStoppedAtStart(new[] { Folds(-1, "unfold") }, "unfold"));
            Assert.False(GhostVisualBuilder.IsClipStoppedAtStart(new[] { Folds(0, "unfold"), Sets(0, "unfold") }, "unfold"));
        }

        [Fact]
        public void AFoldedDeployable_StartsInItsModelsPose_AndOneSavedOutDoesNot()
        {
            foreach (bool extended in new[] { false, true })
            {
                DeployableGhostInfo dish = Clip(0, 2f);
                dish.startPoses = new DeployStartPose[0];
                var state = new GhostPlaybackState
                {
                    deployableInfos = new Dictionary<uint, DeployableGhostInfo> { { Pid, dish } },
                    snapshotBaselines = new Dictionary<uint, SnapshotPartBaseline>
                    {
                        { Pid, new SnapshotPartBaseline { deployableExtended = extended } },
                    },
                };
                GhostPlaybackLogic.ApplySnapshotBaselines(state);
                Assert.Equal(!extended, dish.atStartPose);
            }
        }

        [Fact]
        public void TheStartPose_IsShownForAStoppedClipSavedStowed_AndKeepsItsFraction()
        {
            DeployableGhostInfo door = Clip(1, 2f), bumper = Clip(5, 1f);
            door.clips = bumper.clips = new List<DeployableGhostInfo> { door, bumper };
            Assert.Equal(0, GhostPlaybackLogic.ShowDeployStartPoses(door));

            door.startPoses = new DeployStartPose[0];
            Assert.Equal(1, GhostPlaybackLogic.ShowDeployStartPoses(door));
            Assert.Equal(0f, door.deployFraction);

            door.currentDeployed = true;
            Assert.Equal(0, GhostPlaybackLogic.ShowDeployStartPoses(door));
            Assert.Equal(0, GhostPlaybackLogic.ShowDeployStartPoses(null));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheFirstDeployEvent_TakesAStoppedClipOffItsStartPose(bool opens)
        {
            // A retract is the seed a split writes after the player closed the doors: 0 to 0, no motion.
            DeployableGhostInfo door = Clip(1, 2f);
            door.startPoses = new DeployStartPose[0];
            Assert.Equal(1, GhostPlaybackLogic.ShowDeployStartPoses(door));
            Assert.True(door.atStartPose);
            var state = new GhostPlaybackState
            {
                deployableInfos = new Dictionary<uint, DeployableGhostInfo> { { Pid, door } },
            };
            GhostPlaybackLogic.ApplyEndMarkedDeployEvent(
                state, door, new PartEvent { ut = 100.0, partPersistentId = Pid, moduleIndex = 1 }, opens);
            Assert.False(door.atStartPose);
        }

        [Fact]
        public void TheSnapshotBaseline_PosesAStoppedClip()
        {
            DeployableGhostInfo door = Clip(1, 2f);
            door.startPoses = new DeployStartPose[0];
            var state = new GhostPlaybackState
            {
                deployableInfos = new Dictionary<uint, DeployableGhostInfo> { { Pid, door } },
                snapshotBaselines = new Dictionary<uint, SnapshotPartBaseline>
                {
                    { Pid, new SnapshotPartBaseline { animateGenericDeployed = false } },
                },
            };
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            GhostPlaybackLogic.ApplySnapshotBaselines(state);
            Assert.Contains(lines, l => l.Contains("[GhostVisual]") && l.Contains("startPoses=1"));
        }

        // ------------------------------------------------------------- the promotion's shown state

        [Fact]
        public void ThePromotion_ReadsEachModulesSpawnState()
        {
            var fact = new PromotionPartFacts
            {
                pid = Pid, partName = "core", animateGenericIndex = 4, animateGenericIndexes = new List<int> { 4, 5 },
                spawn = new SnapshotPartBaseline
                {
                    animateGenericDeployed = false,
                    deployModuleStates = new List<KeyValuePair<int, bool>>
                    {
                        new KeyValuePair<int, bool>(4, false), new KeyValuePair<int, bool>(5, true),
                    },
                },
            };
            var live = new PartTrackingSets();
            ulong key4 = FlightRecorder.EncodeEngineKey(Pid, 4), key5 = FlightRecorder.EncodeEngineKey(Pid, 5);
            live.deployedAnimateGenericModules.Add(key4);
            PartTrackingSets shown = PartStateSeeder.BuildShownStates(
                live, new List<PromotionPartFacts> { fact }, new List<PartEvent>());
            Assert.DoesNotContain(key4, shown.deployedAnimateGenericModules);
            Assert.Contains(key5, shown.deployedAnimateGenericModules);
        }
    }
}
