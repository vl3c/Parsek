using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.TestCommands;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Stock control surfaces on the ghost (todo PARTPARITY-SURFACE-MOTION): the deploy time at
    /// stock's 25 deg/s flight actuator speed, the displaceVelocity blade snap, the stock default
    /// transform name, and the signed deflection a deploy event records and the ghost composes the
    /// way stock does. Headless: infos carry transforms with no Transform, so the pose is read off
    /// the stored deployed rotation.
    /// </summary>
    [Collection("Sequential")]
    public class SurfaceDeployMotionTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SurfaceDeployMotionTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private const uint Pid = 100000u;

        private static void Near(double expected, double actual, int precision = 4)
            => Assert.Equal(expected, actual, precision);

        private static void SameRotation(Quaternion expected, Quaternion actual)
        {
            foreach (Vector3 v in new[] { new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, 1f), new Vector3(1f, 0f, 0f) })
            {
                Vector3 a = TrajectoryMath.PureRotateVector(expected, v);
                Vector3 b = TrajectoryMath.PureRotateVector(actual, v);
                Near(a.x, b.x); Near(a.y, b.y); Near(a.z, b.z);
            }
        }

        // ------------------------------------------------------------------ config (M3)

        [Fact]
        public void Config_NoTransformName_UsesStockDefault()
        {
            // R8winglet and winglet3 name no transformName; stock's KSPField default is obj_ctrlSrf.
            var c = GhostVisualBuilder.ResolveSurfaceDeployConfig(null, "15", null, null);
            Assert.Equal("obj_ctrlSrf", c.transformName);
            Near(15.0, c.deployAngleDeg);
            Assert.False(c.displaceVelocity);
        }

        [Fact]
        public void Config_MissingRange_UsesStockDefault15_AndDeployAngleDefaultsToRange()
        {
            var c = GhostVisualBuilder.ResolveSurfaceDeployConfig("ctrlSrf", null, null, null);
            Assert.Equal("ctrlSrf", c.transformName);
            Near(15.0, c.deployAngleDeg);

            c = GhostVisualBuilder.ResolveSurfaceDeployConfig("ctrlSrf", "25", null, "garbage");
            Near(25.0, c.deployAngleDeg);
            Assert.False(c.displaceVelocity);
        }

        [Fact]
        public void Config_ExplicitDeployAngle_AndDisplaceVelocity()
        {
            var c = GhostVisualBuilder.ResolveSurfaceDeployConfig("blades", "60", "-12.5", "True");
            Near(-12.5, c.deployAngleDeg);
            Assert.True(c.displaceVelocity);
            Assert.True(GhostVisualBuilder.ResolveSurfaceDeployConfig("blades", "60", null, "true\t").displaceVelocity);
            Near(15.0, GhostVisualBuilder.ResolveSurfaceDeployConfig("x", "NaN", null, null).deployAngleDeg);
        }

        // ------------------------------------------------------------------ timing (M1, M2)

        [Theory]
        [InlineData(10f, 0.4f)]   // AdvancedCanard
        [InlineData(15f, 0.6f)]   // airliner surfaces, CanardController
        [InlineData(20f, 0.8f)]   // elevons
        [InlineData(25f, 1.0f)]   // tailfin, shuttle elevons
        [InlineData(70f, 2.8f)]   // airbrake
        [InlineData(-25f, 1.0f)]
        public void FixedSurface_ClipIsTravelAtStockFlightSpeed(float angle, float seconds)
        {
            Near(seconds, GhostPlaybackLogic.SurfaceDeployClipSeconds(angle, snaps: false));
        }

        [Fact]
        public void Blade_ClipIsTheShortestClip_AndZeroAngleFallsBackToDefault()
        {
            Near(GhostPlaybackLogic.MinDeployableClipSeconds, GhostPlaybackLogic.SurfaceDeployClipSeconds(60f, snaps: true));
            Near(GhostPlaybackLogic.DefaultDeployableClipSeconds, GhostPlaybackLogic.SurfaceDeployClipSeconds(0f, snaps: false));
            Near(0.0, GhostPlaybackLogic.SurfaceDeployMotionSeconds(float.NaN));
        }

        [Theory]
        [InlineData(25.0, 25.0, false, 1.0)]
        [InlineData(10.0, 25.0, false, 0.4)]
        [InlineData(60.0, 25.0, true, 0.25)]
        [InlineData(15.0, 25.0, true, 0.25)]
        public void Planner_PredictsSurfaceTime_AndABladeSnap(double angle, double speed, bool displace, double expected)
        {
            Near(expected, PartParityMotionRules.SurfacePredictedSeconds(angle, speed, displace));
        }

        private static DeployableGhostInfo SurfaceInfo(bool snaps, float angle, Quaternion neutral)
        {
            SurfaceDeflectionComposition c = snaps ? SurfaceDeflectionComposition.Blade : SurfaceDeflectionComposition.Fixed;
            return new DeployableGhostInfo
            {
                partPersistentId = Pid,
                transforms = new List<DeployableTransformState>
                {
                    new DeployableTransformState
                    {
                        stowedRot = neutral,
                        deployedRot = neutral * TrajectoryMath.PureAngleAxis(angle, Vector3.right),
                    },
                },
                clipLengthSeconds = GhostPlaybackLogic.SurfaceDeployClipSeconds(angle, snaps),
                surfaceComposition = c,
                surfaceClipAngleDeg = Math.Abs(angle),
                snapsOnEvent = snaps,
            };
        }

        private static GhostPlaybackState StateWith(DeployableGhostInfo info)
            => new GhostPlaybackState
            {
                deployableInfos = new Dictionary<uint, DeployableGhostInfo> { [info.partPersistentId] = info },
            };

        [Fact]
        public void BladeDeploy_Snaps_NoTransitionArmed()
        {
            var info = SurfaceInfo(snaps: true, angle: 60f, neutral: Quaternion.identity);
            var state = StateWith(info);
            GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state,
                new PartEvent { ut = 10.0, partPersistentId = Pid, eventType = PartEventType.DeployableExtended, value = -60f },
                deployed: true, immediate: false);
            Assert.False(info.transitionActive);
            Assert.True(info.currentDeployed);
        }

        [Fact]
        public void FixedDeploy_ArmsATransitionOfTheTravelAtStockSpeed()
        {
            var info = SurfaceInfo(snaps: false, angle: 25f, neutral: Quaternion.identity);
            var state = StateWith(info);
            GhostPlaybackLogic.ApplyDeployableStateWithOutcome(state,
                new PartEvent { ut = 10.0, partPersistentId = Pid, eventType = PartEventType.DeployableExtended, value = -25f },
                deployed: true, immediate: false);
            Assert.True(info.transitionActive);
            Near(1.0, info.clipLengthSeconds);
            Near(0.5, GhostPlaybackLogic.ComputeDeployableTransitionFraction(10.5, info.transitionStartUT,
                info.transitionStartFraction, info.transitionTargetFraction, info.clipLengthSeconds, out bool complete), 3);
            Assert.False(complete);
        }

        // ------------------------------------------------------------------ signed pose (M4)

        [Fact]
        public void Compose_Fixed_IsPreMultipliedAboutTheParentAxis()
        {
            // A neutral rotated 180 deg about y flips its own x axis: a post-multiplied +25 (the
            // pre-fix ghost) turns the opposite way to stock's AngleAxis(25, right) * neutral.
            Quaternion neutral = TrajectoryMath.PureAngleAxis(180f, Vector3.up);
            Quaternion stock = TrajectoryMath.PureAngleAxis(25f, Vector3.right) * neutral;
            SameRotation(stock, GhostPlaybackLogic.ComposeSurfaceDeployedRotation(neutral, 25f, SurfaceDeflectionComposition.Fixed));
            Quaternion postMultiplied = neutral * TrajectoryMath.PureAngleAxis(25f, Vector3.right);
            Vector3 a = TrajectoryMath.PureRotateVector(stock, Vector3.forward);
            Vector3 b = TrajectoryMath.PureRotateVector(postMultiplied, Vector3.forward);
            Assert.True(Math.Sign(a.y) != Math.Sign(b.y), "post-multiplying turns the flap the other way");
        }

        [Fact]
        public void Compose_Blade_IsNeutralTimesNegatedAngle()
        {
            Quaternion neutral = TrajectoryMath.PureAngleAxis(30f, Vector3.forward);
            SameRotation(neutral * TrajectoryMath.PureAngleAxis(60f, Vector3.right),
                GhostPlaybackLogic.ComposeSurfaceDeployedRotation(neutral, -60f, SurfaceDeflectionComposition.Blade));
            SameRotation(neutral, GhostPlaybackLogic.ComposeSurfaceDeployedRotation(neutral, 10f, SurfaceDeflectionComposition.None));
        }

        [Theory]
        [InlineData(true, 0f, false)]          // recorded before the value existed
        [InlineData(true, 0.005f, false)]
        [InlineData(true, float.NaN, false)]
        [InlineData(false, -25f, false)]       // a retract never re-poses
        [InlineData(true, -25f, true)]
        public void ShouldApply_OnlyARecordedDeployValue(bool deployed, float value, bool expected)
        {
            var info = SurfaceInfo(snaps: false, angle: 25f, neutral: Quaternion.identity);
            Assert.Equal(expected, GhostPlaybackLogic.ShouldApplyRecordedSurfaceDeflection(info, deployed, value));
        }

        [Fact]
        public void ShouldApply_NotForANonSurfaceInfo()
        {
            var info = new DeployableGhostInfo { partPersistentId = Pid, transforms = new List<DeployableTransformState>() };
            Assert.False(GhostPlaybackLogic.ShouldApplyRecordedSurfaceDeflection(info, true, -25f));
        }

        [Fact]
        public void ZeroValue_KeepsTheBuiltPose()
        {
            Quaternion neutral = TrajectoryMath.PureAngleAxis(180f, Vector3.up);
            var info = SurfaceInfo(snaps: false, angle: 25f, neutral: neutral);
            Quaternion built = info.transforms[0].deployedRot;
            Assert.False(GhostPlaybackLogic.ApplyRecordedSurfaceDeflection(info, true, 0f));
            SameRotation(built, info.transforms[0].deployedRot);
            Near(1.0, info.clipLengthSeconds);
        }

        [Fact]
        public void RecordedValue_RePosesTheStockWay_AndScalesTheClip()
        {
            Quaternion neutral = TrajectoryMath.PureAngleAxis(180f, Vector3.up);
            var info = SurfaceInfo(snaps: false, angle: 25f, neutral: neutral);
            Assert.True(GhostPlaybackLogic.ApplyRecordedSurfaceDeflection(info, true, -12.5f));
            SameRotation(TrajectoryMath.PureAngleAxis(-12.5f, Vector3.right) * neutral, info.transforms[0].deployedRot);
            Near(0.5, info.clipLengthSeconds);
            Near(12.5, info.surfaceClipAngleDeg);
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]") && l.Contains("Surface deflection applied"));
        }

        [Fact]
        public void RecordedValue_KeepsAClipFactorAppliedAfterTheBuild()
        {
            // The harness slow control doubles the built clip: a recorded value of the same travel
            // must not undo it.
            var info = SurfaceInfo(snaps: false, angle: 70f, neutral: Quaternion.identity);
            info.clipLengthSeconds *= 2f;
            Assert.True(GhostPlaybackLogic.ApplyRecordedSurfaceDeflection(info, true, 70f));
            Near(5.6, info.clipLengthSeconds);
        }

        [Fact]
        public void RecordedValue_OnABlade_KeepsItsSnapClip()
        {
            var info = SurfaceInfo(snaps: true, angle: 60f, neutral: Quaternion.identity);
            Assert.True(GhostPlaybackLogic.ApplyRecordedSurfaceDeflection(info, true, -30f));
            Near(GhostPlaybackLogic.MinDeployableClipSeconds, info.clipLengthSeconds);
            SameRotation(TrajectoryMath.PureAngleAxis(30f, Vector3.right), info.transforms[0].deployedRot);
        }

        // ------------------------------------------------------------------ recorder math (M4)

        [Theory]
        // part right of the centre of mass: stock's num = +1, deflection = -deployAngle
        [InlineData(25f, 25f, false, false, false, false, 1f, 0.8f, -25f)]
        // left of it: +deployAngle
        [InlineData(25f, 25f, false, false, false, false, 1f, -0.8f, 25f)]
        // exactly on it: Unity's Sign(0) is 1
        [InlineData(25f, 25f, false, false, false, false, 1f, 0f, -25f)]
        // deployInvert flips
        [InlineData(25f, 25f, true, false, false, false, 1f, 0.8f, 25f)]
        // a variant's reverse deploy direction flips the result
        [InlineData(25f, 25f, false, false, false, false, -1f, 0.8f, 25f)]
        // mirror deploy ignores the centre of mass
        [InlineData(15f, 15f, false, true, true, false, 1f, 0.8f, 15f)]
        [InlineData(15f, 15f, false, true, true, true, 1f, -0.8f, -15f)]
        [InlineData(15f, 15f, false, false, true, false, 1f, -0.8f, -15f)]
        // clamped to 1.5 x the range
        [InlineData(100f, 20f, false, false, false, false, 1f, -0.8f, 30f)]
        public void Recorder_FixedSurfaceDeflection_MirrorsStock(float deployAngle, float range, bool deployInvert,
            bool partDeployInvert, bool usesMirrorDeploy, bool mirrorDeploy, float direction, float comSideX, float expected)
        {
            Near(expected, SurfaceDeployDeflection.FixedSurfaceDeflection(deployAngle, range, deployInvert,
                partDeployInvert, usesMirrorDeploy, mirrorDeploy, direction, comSideX));
        }

        [Theory]
        [InlineData(60f, 60f, false, false, -1f, -60f)]   // a clockwise variant
        [InlineData(60f, 60f, false, false, 1f, 60f)]
        [InlineData(15f, 15f, true, false, 1f, -15f)]
        [InlineData(15f, 15f, true, true, 1f, 15f)]
        [InlineData(40f, 15f, false, false, 1f, 22.5f)]
        public void Recorder_BladeDeflection_MirrorsStock(float deployAngle, float range, bool deployInvert,
            bool partDeployInvert, float direction, float expected)
        {
            Near(expected, SurfaceDeployDeflection.BladeDeflection(deployAngle, range, deployInvert, partDeployInvert, direction));
        }

        [Theory]
        [InlineData(70f, 70f, false, 70f)]
        [InlineData(70f, 70f, true, -70f)]
        [InlineData(200f, 70f, false, 105f)]
        public void Recorder_AirbrakeDeflection_MirrorsStock(float angle, float range, bool deployInvert, float expected)
        {
            Near(expected, SurfaceDeployDeflection.AirbrakeDeflection(angle, range, deployInvert));
        }

        [Fact]
        public void Recorder_SignAndRecordable()
        {
            Assert.Equal(1f, SurfaceDeployDeflection.UnitySign(0f));
            Assert.Equal(-1f, SurfaceDeployDeflection.UnitySign(-0.001f));
            Assert.False(SurfaceDeployDeflection.IsRecordable(0f));
            Assert.False(SurfaceDeployDeflection.IsRecordable(float.NaN));
            Assert.True(SurfaceDeployDeflection.IsRecordable(-25f));
            Assert.Equal(GhostPlaybackLogic.MinRecordedSurfaceDeflectionDeg, SurfaceDeployDeflection.MinRecordableDeflectionDeg);
        }

        [Fact]
        public void Recorder_NonSurfaceEventsKeepTheirValue()
        {
            var evt = new PartEvent { eventType = PartEventType.DeployableRetracted, value = 0f, partName = "tailfin" };
            Assert.Equal(0f, PartStatePoller.WithSurfaceDeployDeflection(evt, null, null, "Recorder").value);
            var ext = new PartEvent { eventType = PartEventType.DeployableExtended, value = 0f, partName = "tailfin" };
            Assert.Equal(0f, PartStatePoller.WithSurfaceDeployDeflection(ext, null, null, "Recorder").value);
            // A module that is no control surface (the characterization fakes) logs nothing.
            Assert.DoesNotContain(logLines, l => l.Contains("Surface deploy deflection"));
        }

        // ------------------------------------------------------------------ the built airbrake pose

        private static ConfigNode SurfaceNode(string name, params string[] keysAndValues)
        {
            var node = new ConfigNode("MODULE");
            node.AddValue("name", name);
            for (int i = 0; i < keysAndValues.Length; i += 2) node.AddValue(keysAndValues[i], keysAndValues[i + 1]);
            return node;
        }

        [Theory]
        [InlineData(null, 60.0)]
        [InlineData("true", -60.0)]
        public void Config_AnAirbrakeTakesStocksSignFromItsConfig(string invert, double expected)
        {
            ConfigNode node = SurfaceNode("ModuleAeroSurface", "transformName", "brake", "ctrlSurfaceRange", "60");
            if (invert != null) node.AddValue("brakeDeployInvert", invert);
            GhostVisualBuilder.SurfaceDeployConfig c = GhostVisualBuilder.ReadSurfaceDeployConfig(node);
            Assert.True(c.airbrake);
            Near(expected, c.deployAngleDeg);
            node.SetValue("aeroDeployAngle", "200", true);
            Near(Math.Sign(expected) * 90.0, GhostVisualBuilder.ReadSurfaceDeployConfig(node).deployAngleDeg);
        }

        [Fact]
        public void Config_AControlSurfaceKeepsItsConfiguredAngle()
        {
            GhostVisualBuilder.SurfaceDeployConfig c = GhostVisualBuilder.ReadSurfaceDeployConfig(
                SurfaceNode("ModuleControlSurface", "ctrlSurfaceRange", "20", "brakeDeployInvert", "true"));
            Assert.False(c.airbrake);
            Near(20.0, c.deployAngleDeg);
        }

        [Fact]
        public void SurfaceModules_EachReadsItsOwnConfigNode()
        {
            var config = new ConfigNode("PART");
            config.AddNode(SurfaceNode("ModuleLiftingSurface"));
            config.AddNode(SurfaceNode("ModuleAeroSurface", "transformName", "brakeL", "ctrlSurfaceRange", "19", "brakeDeployInvert", "true"));
            config.AddNode(SurfaceNode("ModuleControlSurface", "transformName", "elevon"));
            config.AddNode(SurfaceNode("ModuleAeroSurface", "transformName", "brakeR", "ctrlSurfaceRange", "19"));
            // The game puts a module of its own in front: the index is the live part's.
            var surfaces = GhostVisualBuilder.CollectSurfaceModules(new List<string>
                { "ModuleLiftingSurface", "KSPModule", "ModuleAeroSurface", "ModuleControlSurface", "ModuleAeroSurface" }, config);
            Assert.Equal(new[] { 2, 3, 4 }, surfaces.ConvertAll(s => s.Key));
            Assert.Equal(new[] { "brakeL", "elevon", "brakeR" }, surfaces.ConvertAll(s => s.Value.transformName));
            Assert.Equal(new[] { -19f, 15f, 19f }, surfaces.ConvertAll(s => s.Value.deployAngleDeg));
        }

        [Fact]
        public void Handover_RestoresEverySurfaceOfAPart()
        {
            var clips = new List<DeployableGhostInfo>
            {
                SurfaceInfo(snaps: false, angle: 25f, neutral: Quaternion.identity),
                SurfaceInfo(snaps: false, angle: 25f, neutral: Quaternion.identity),
            };
            foreach (DeployableGhostInfo clip in clips) clip.clips = clips;
            Assert.True(GhostPlaybackLogic.ApplyRecordedSurfaceDeflection(clips[1], true, -10f));
            GhostPlaybackLogic.RestoreBuiltSurfaceDeflection(clips[0]);
            SameRotation(TrajectoryMath.PureAngleAxis(25f, Vector3.right), clips[1].transforms[0].deployedRot);
        }

        // ------------------------------------------------------------------ seeds

        [Fact]
        public void Seeds_CarryTheLiveDeflection_OnEverySeedPath()
        {
            var fixedModule = (ModuleAeroSurface)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(ModuleAeroSurface));
            fixedModule.moduleName = "ModuleAeroSurface";
            fixedModule.aeroDeployAngle = 60f;
            fixedModule.ctrlSurfaceRange = 60f;
            fixedModule.deployInvert = true;
            Vessel v = ModPartModuleTests.MakeVessel("brake", fixedModule);
            uint pid = v.parts[0].persistentId;
            var names = new Dictionary<uint, string> { { pid, "brake" } };
            var live = new PartTrackingSets();
            live.deployedAeroSurfaceModules.Add(FlightRecorder.EncodeEngineKey(pid, 0));

            Assert.Equal(-60f, Assert.Single(PartStateSeeder.EmitSeedEvents(live, names, 100.0, "Recorder", v)).value);
            Assert.Equal(-60f, Assert.Single(PartStateSeeder.EmitDiffEvents(
                new PartTrackingSets(), live, names, 100.0, "BgRecorder", vessel: v)).value);
            Assert.Equal(0f, Assert.Single(PartStateSeeder.EmitSeedEvents(live, names, 100.0, "Recorder")).value);

            var promoted = new List<PartEvent>();
            var fact = new PromotionPartFacts
            {
                pid = pid, partName = "brake", aeroSurfaceIndex = 0,
                spawn = new SnapshotPartBaseline { surfaceDeployed = false },
            };
            PartStateSeeder.EmitPromotionStateEvents(live, new List<PromotionPartFacts> { fact },
                new List<PartEvent>(), promoted, 50.0, 60.0, 100.0, "Recorder", v);
            Assert.Equal(-60f, Assert.Single(promoted).value);
        }

        // A ship that splits off with a flap open has no start snapshot and no deploy event yet: the
        // snapshot its ghost spawns from says open, but not to which side (todo SPLIT-OFF-OPEN-FLAP-WRONG-SIDE).
        [Theory]
        [InlineData(false, 60f, true)]
        // The start seeds already wrote the side, or there is none to write.
        [InlineData(true, 60f, false)]
        [InlineData(false, 0f, false)]
        public void Promotion_OfASplitOffShip_WritesTheSideOfAnOpenSurface(bool recorded, float angle, bool written)
        {
            var fixedModule = ModPartModuleTests.Module<ModuleAeroSurface>("ModuleAeroSurface");
            fixedModule.aeroDeployAngle = angle;
            fixedModule.ctrlSurfaceRange = 60f;
            fixedModule.deployInvert = true;
            Vessel v = ModPartModuleTests.MakeVessel("brake", fixedModule);
            uint pid = v.parts[0].persistentId;
            var live = new PartTrackingSets();
            live.deployedAeroSurfaceModules.Add(FlightRecorder.EncodeEngineKey(pid, 0));
            var fact = new PromotionPartFacts { pid = pid, partName = "brake", aeroSurfaceIndex = 0 };
            var events = new List<PartEvent>();
            if (recorded)
                events.Add(new PartEvent { ut = 50.0, partPersistentId = pid, eventType = PartEventType.DeployableExtended, value = -60f });

            var emitted = new List<PartEvent>();
            PartStateSeeder.EmitPromotionStateEvents(live, new List<PromotionPartFacts> { fact },
                events, emitted, 50.0, 60.0, 100.0, "Recorder", v);
            Assert.Equal(written ? new[] { -60f } : new float[0], emitted.Select(e => e.value));
            Assert.All(emitted, e => Assert.Equal((PartEventType.DeployableExtended, 0), (e.eventType, e.moduleIndex)));
        }

        [Fact]
        public void Promotion_ComparesEachSurfaceWithItsOwnSavedState()
        {
            var fact = new PromotionPartFacts
            {
                pid = Pid, partName = "flap", aeroSurfaceIndex = 1,
                spawn = new SnapshotPartBaseline
                {
                    surfaceDeployed = false,
                    deployModuleStates = new List<KeyValuePair<int, bool>>
                        { new KeyValuePair<int, bool>(1, false), new KeyValuePair<int, bool>(2, true) },
                },
            };
            fact.moduleFamilies[1] = PromotionModuleFamily.AeroSurface;
            fact.moduleFamilies[2] = PromotionModuleFamily.AeroSurface;
            var events = new List<PartEvent>();
            PartStateSeeder.EmitPromotionStateEvents(new PartTrackingSets(), new List<PromotionPartFacts> { fact },
                new List<PartEvent>(), events, 50.0, 60.0, 100.0, "Recorder");
            PartEvent evt = Assert.Single(events);
            Assert.Equal((PartEventType.DeployableRetracted, 2), (evt.eventType, evt.moduleIndex));
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void SteeringMotion_LeavesOnlyTheDeployedSurfaceAlone(bool firstOpen, bool secondOpen)
        {
            var first = new DeployableGhostInfo { partPersistentId = Pid, moduleIndex = 1, currentDeployed = firstOpen };
            var second = new DeployableGhostInfo { partPersistentId = Pid, moduleIndex = 2, currentDeployed = secondOpen };
            first.clips = second.clips = new List<DeployableGhostInfo> { first, second };
            var state = new GhostPlaybackState
                { deployableInfos = new Dictionary<uint, DeployableGhostInfo> { { Pid, first } } };

            Assert.Equal(firstOpen, GhostPlaybackLogic.IsDeployablePoseHeldForSurface(state, Pid, 1));
            Assert.Equal(secondOpen, GhostPlaybackLogic.IsDeployablePoseHeldForSurface(state, Pid, 2));
            second.transitionActive = true;
            Assert.True(GhostPlaybackLogic.IsDeployablePoseHeldForSurface(state, Pid, 2));
        }

        // ------------------------------------------------------------------ split seeds

        [Fact]
        public void SplitSeed_CarriesTheRecordedDeflection()
        {
            var events = new List<PartEvent>
            {
                new PartEvent { ut = 100.0, partPersistentId = Pid, eventType = PartEventType.DeployableExtended,
                    partName = "tailfin", value = -25f },
            };
            var seeds = RecordingOptimizer.BuildTransientStateSeeds(events, splitUT: 300.0);
            Assert.Contains(seeds, s => s.eventType == PartEventType.DeployableExtended && s.value == -25f);
        }
    }
}
