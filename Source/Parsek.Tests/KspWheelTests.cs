using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// KSPWheel parts on the ghost (Kerbal Foundries; todo USI-FOUNDRIES-PARTS): what the wheel library's
    /// modules say about a part, and how its wheels stand, steer and turn from the recorded path. The
    /// configs are the shapes Kerbal Foundries 2.4.8.18 ships.
    /// </summary>
    [Collection("Sequential")]
    public class KspWheelTests : IDisposable
    {
        public KspWheelTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ConfigNode Module(string name, params string[] keysAndValues)
        {
            var m = new ConfigNode("MODULE");
            m.AddValue("name", name);
            for (int i = 0; i < keysAndValues.Length; i += 2) m.AddValue(keysAndValues[i], keysAndValues[i + 1]);
            return m;
        }

        private static ConfigNode With(ConfigNode module, string child, params string[] keysAndValues)
        {
            ConfigNode node = module.AddNode(child);
            for (int i = 0; i < keysAndValues.Length; i += 2) node.AddValue(keysAndValues[i], keysAndValues[i + 1]);
            return module;
        }

        private static ConfigNode Part(params ConfigNode[] modules)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", "KF-Test");
            foreach (ConfigNode m in modules) part.AddNode(m);
            return part;
        }

        private static ConfigNode FoldingLeg() => Part(
            Module("KSPWheelBase", "wheelColliderName", "WheelCollider", "wheelRadius", "0.14", "suspensionTravel", "1.25"),
            Module("KSPWheelSuspension", "suspensionName", "Suspension", "suspensionAxis", "0, 1, 0", "retractedPosition", "0"),
            Module("KSPWheelDeployment", "animationName", "KF-LegFolding-Deploy"),
            With(Module("KSPWheelAdjustableDeployment", "useDeployModule", "true"),
                "TRANSFORM", "transformName", "ExtensionPiston", "localPosition", "0,0,1.25"),
            With(Module("KSPWheelAdjustableDeployment", "useDeployModule", "true"),
                "TRANSFORM", "transformName", "MainPiston", "localRotation", "0, -45, 0"));

        [Fact]
        public void APartWithoutTheLibrary_HasNoSpec()
        {
            Assert.Null(KspWheelSpec.Parse(Part(Module("ModuleWheelBase", "radius", "1")), null));
            Assert.Null(KspWheelSpec.Parse(null, null));
        }

        [Fact]
        public void ALeg_FoldsByItsDeploymentModule_AndItsSlidersComeFromTheSavedPart()
        {
            ConfigNode saved = Part(
                Module("KSPWheelBase", "persistentState", "RETRACTED", "springRating", "0.25"),
                Module("KSPWheelAdjustableDeployment", "ControlValue", "0"),
                Module("KSPWheelAdjustableDeployment", "ControlValue", "0.5"));
            KspWheelSpec spec = KspWheelSpec.Parse(FoldingLeg(), saved);

            Assert.True(spec.folds);
            Assert.Equal("KF-LegFolding-Deploy", spec.foldClip);
            KspWheelColliderSpec wheel = spec.bases.Single().Single();
            Assert.Equal("WheelCollider", wheel.colliderName);
            Assert.Equal(0.14f, wheel.radius);
            Assert.Equal(1.25f, wheel.travel);
            Assert.Equal(0.25f, spec.springRatings.Single());
            KspWheelStrutSpec strut = spec.struts.Single();
            Assert.Equal("Suspension", strut.piece.transformName);
            Assert.Equal(0f, strut.retractedPosition);
            Assert.Same(wheel, spec.WheelOf(strut.piece));
            // The slider left at 0 moves nothing.
            KspWheelSliderSpec slider = spec.sliders.Single();
            Assert.Equal("MainPiston", slider.transformName);
            Assert.Equal(new Vector3(0f, -22.5f, 0f), slider.eulerAngles);
            Assert.True(slider.followsDeploy);
        }

        [Fact]
        public void ATrack_BindsEachPieceToItsOwnWheel()
        {
            ConfigNode wheels = Module("KSPWheelBase");
            With(wheels, "WHEEL", "colliderName", "WC1", "radius", "0.2", "travel", "0.3", "load", "0.5");
            With(wheels, "WHEEL", "colliderName", "WC2", "radius", "0.4", "travel", "0.5", "load", "0.25", "indexInDuplicates", "1");
            KspWheelSpec spec = KspWheelSpec.Parse(Part(wheels,
                Module("KSPWheelRotation", "wheelMeshName", "W2", "rotationAxis", "1,0,0", "wheelIndex", "1"),
                Module("KSPWheelSuspension", "suspensionName", "S1", "secondaryWheels", "1, x"),
                Module("KSPWheelRotation", "wheelMeshName", "W9", "wheelIndex", "9"),
                Module("KSPWheelSteering", "steeringName", "St", "maxSteeringAngle", "-20")), null);

            Assert.Equal(2, spec.bases.Single().Count);
            Assert.Equal(0.4f, spec.WheelOf(spec.rollers[0]).radius);
            Assert.Equal(1, spec.WheelOf(spec.rollers[0]).duplicateIndex);
            Assert.Equal(new Vector3(1f, 0f, 0f), spec.rollers[0].axis);
            Assert.Null(spec.WheelOf(spec.rollers[1]));
            Assert.Equal(new[] { 1 }, spec.struts.Single().secondaryWheels);
            Assert.Equal(20f, spec.steers.Single().maxDegrees);
            Assert.False(spec.folds);
        }

        private static KspWheelSpec Gear(string wheelAngle, string flipped, bool sideMode)
            => KspWheelSpec.Parse(
                Part(Module("KSPWheelBase", "suspensionTravel", "0.25"),
                    Module("KSPWheelAdjustableGear", "wheelMeshName", "ALG-Small-Wheel", "allowFlip", "true",
                        "sideMode", sideMode ? "true" : "false", "maxExtension", "0.5", "maxSteeringAngle", "40",
                        "mainStrutRetractedAngle", "90", "secStrutRetractedAngle", "80", "wheelBogeyRetractedAngle", "10"),
                    Module("KSPWheelSteering", "maxSteeringAngle", "30")),
                Part(Module("KSPWheelBase"),
                    Module("KSPWheelAdjustableGear", "strutRotation", "-20", "wheelRotation", wheelAngle,
                        "strutExtension", "0.5", "isFlipped", flipped),
                    Module("KSPWheelSteering", "steeringLimit", "0.5")));

        [Fact]
        public void ALandingGear_IsReadFromItsModuleAndTheBuild()
        {
            KspWheelSpec spec = Gear("0", "False", sideMode: false);
            Assert.True(spec.folds);
            Assert.Null(spec.foldClip);
            Assert.Equal(0.25f, spec.foldSpeed);
            Assert.Equal(0.25f, spec.gear.extension);
            Assert.Equal(-20f, spec.gear.strutAngle);
            Assert.Equal("ALG-Small-Wheel", spec.rollers.Single().transformName);
            Assert.Equal(new Vector3(1f, 0f, 0f), spec.rollers.Single().axis);
            // The gear's own limit counts, and a tilted wheel never steers.
            Assert.Equal(20f, spec.steers.Single().maxDegrees);
            Assert.Equal(0f, Gear("15", "False", sideMode: false).steers.Single().maxDegrees);
        }

        // The stages of KSPWheelAdjustableGear.updateAnimation at their ends and middles.
        [Theory]
        [InlineData(0f, 90f, 80f, 0f, 0f, 0f, 0f)]
        [InlineData(0.075f, 90f, 80f, 0f, 0f, 45f, 45f)]
        [InlineData(0.275f, 45f, 80f, 0f, 0f, 90f, 90f)]
        [InlineData(0.5f, 0f, 40f, 0f, 0f, 90f, 90f)]
        [InlineData(0.725f, 0f, 0f, -10f, 0.5f, 45f, 100f)]
        [InlineData(0.9f, 0f, 0f, -20f, 1f, 0f, 110f)]
        [InlineData(1f, 0f, 0f, -20f, 1f, 0f, 110f)]
        public void ALandingGear_GoesThroughTheLibrarysStages(
            float time, float strutFold, float wheelFold, float strut, float reach, float sideDoors, float rearDoor)
        {
            KspWheelGearPose pose = KspWheelSpec.GearPoseAt(Gear("0", "False", sideMode: false).gear, time);
            Assert.Equal((double)strutFold, pose.strutFold, 3);
            Assert.Equal((double)wheelFold, pose.wheelFold, 3);
            Assert.Equal(wheelFold / 8.0, pose.bogeyFold, 3);
            Assert.Equal((double)strut, pose.strutAngle, 3);
            Assert.Equal((double)reach, pose.reach, 3);
            Assert.Equal((double)sideDoors, pose.sideDoors, 3);
            Assert.Equal((double)rearDoor, pose.rearDoor, 3);
        }

        [Theory]
        [InlineData("False", false, -20f, 15f, 80f)]
        [InlineData("True", false, 20f, 15f, -80f)]
        [InlineData("True", true, -20f, -15f, 80f)]
        public void AFlippedGear_MirrorsWhatTheLibraryMirrors(
            string flipped, bool sideMode, float strut, float wheel, float wheelFold)
        {
            KspWheelGearSpec gear = Gear("15", flipped, sideMode).gear;
            Assert.Equal(strut, KspWheelSpec.GearPoseAt(gear, 1f).strutAngle);
            Assert.Equal(wheel, KspWheelSpec.GearPoseAt(gear, 1f).wheelAngle);
            Assert.Equal(wheelFold, KspWheelSpec.GearPoseAt(gear, 0f).wheelFold);
        }

        [Fact]
        public void ABelt_ReadsItsTrackAndTheSideThePlayerChose()
        {
            ConfigNode part = Part(Module("KSPWheelBase"), Module("KSPWheelTracks", "trackLength", "-8", "wheelIndex", "2"));
            KspWheelBeltSpec belt = KspWheelSpec.Parse(part, null).belts.Single();
            Assert.Equal(-8f, belt.length);
            Assert.Equal(1, belt.direction);
            Assert.Equal(2, belt.piece.wheelIndex);
            Assert.Equal(-1, KspWheelSpec.Parse(part,
                Part(Module("KSPWheelTracks", "invertTrackTexture", "True"))).belts.Single().direction);
        }

        [Theory]
        [InlineData(0f, 2f, 8f, 1, 0.75f)]
        [InlineData(0f, 2f, -8f, 1, 0.25f)]
        [InlineData(0.9f, 2f, 8f, -1, 0.15f)]
        [InlineData(0.5f, 80f, 8f, 1, 0.5f)]
        [InlineData(0.5f, 2f, 0f, 1, 0.5f)]
        public void ABelt_RunsWithTheGroundAndStaysWithinOneTexture(
            float offset, float meters, float length, int direction, float expected)
            => Assert.Equal((double)expected, KspWheelSpec.NextBeltOffset(offset, meters, length, direction), 4);

        private static KspWheelSpec Walker(string maxSpeed, params string[] clip)
        {
            ConfigNode wheels = maxSpeed == null ? Module("KSPWheelBase") : Module("KSPWheelBase", "maxSpeed", maxSpeed);
            for (int i = 1; i <= 3; i++)
                With(wheels, "WHEEL", "colliderName", "wheelCollider" + i, "radius", i == 2 ? "0.3" : "0.1");
            return KspWheelSpec.Parse(Part(wheels, Module("KSPWheelDeployment", "animationName", "deploy"),
                Module("KSPWheelAnimation", new[] { "animationName", "walk", "wheelIndex", "2" }.Concat(clip).ToArray())), null);
        }

        [Fact]
        public void WalkingLegs_ReadTheirClipAndItsSpeed()
        {
            KspWheelDriveClipSpec walk = Walker("12", "animationSpeed", "10", "invertAnimation", "true").driveClips.Single();
            Assert.Equal("walk", walk.clipName);
            Assert.Equal(2, walk.piece.wheelIndex);
            Assert.Equal(-10.0 / 12.0, walk.clipSecondsPerMeter, 4);
            Assert.True(walk.wraps);
            // Without a top speed of its own a base has that of its largest wheel at 400 turns a minute.
            walk = Walker(null, "wrap", "false").driveClips.Single();
            Assert.Equal(1.0 / (0.3 * 400.0 * 2.0 * Math.PI / 60.0), walk.clipSecondsPerMeter, 4);
            Assert.False(walk.wraps);
        }

        [Fact]
        public void AWalkOnAWheelThatIsNotThere_HasNoWheel()
        {
            KspWheelSpec spec = KspWheelSpec.Parse(Part(Module("KSPWheelBase"),
                Module("KSPWheelAnimation", "animationName", "walk", "wheelIndex", "4")), null);
            Assert.Null(spec.WheelOf(spec.driveClips.Single().piece));
        }

        [Theory]
        [InlineData(1f, 0.5f, 0.5f, true, 0.25f, 0.25f)]
        [InlineData(0.25f, 1f, -0.5f, true, 0.75f, 0.75f)]
        [InlineData(0.75f, 10f, 0.5f, true, 0.75f, 0.75f)]
        [InlineData(1f, 0f, 0.5f, true, 0f, 0f)]
        [InlineData(1f, 0.5f, 0.5f, false, 1.25f, 0.75f)]
        [InlineData(1.75f, 1f, 0.5f, false, 0.25f, 0.25f)]
        [InlineData(0.25f, 1f, -0.5f, false, 1.75f, 0.25f)]
        public void AWalk_GoesWithTheGround(
            float phase, float meters, float clipsPerMeter, bool wraps, float next, float position)
        {
            float moved = KspWheelSpec.NextDrivePhase(phase, meters, clipsPerMeter, wraps);
            Assert.Equal((double)next, moved, 4);
            Assert.Equal((double)position, KspWheelSpec.DriveClipPosition(moved, wraps), 4);
        }

        [Fact]
        public void AWalkThatNeverMoved_StandsWhereTheLibraryPutsIt()
        {
            Assert.Equal(0f, KspWheelSpec.DriveClipPosition(1f, wraps: true));
            Assert.Equal(1f, KspWheelSpec.DriveClipPosition(1f, wraps: false));
        }

        [Fact]
        public void ALoopCycle_StartsTheWalkOver()
        {
            var set = new KspWheelGhostSet();
            var part = new KspWheelPartGhostInfo();
            var walk = new KspWheelDriveClip { phase = 0.4f, written = new ModClipGhostInfo() };
            part.driveClips.Add(walk);
            set.parts.Add(part);
            GhostPlaybackLogic.ResetKspWheels(set);
            Assert.Equal(1f, walk.phase);
            Assert.Null(walk.written);
        }

        [Theory]
        [InlineData("False", "0.5", 10f)]
        [InlineData("True", "0.5", 0f)]
        [InlineData(null, null, 20f)]
        public void TheSavedSteering_LocksOrLimitsTheTurn(string locked, string limit, float expected)
        {
            ConfigNode saved = Module("KSPWheelSteering");
            if (locked != null) saved.AddValue("steeringLocked", locked);
            if (limit != null) saved.AddValue("steeringLimit", limit);
            KspWheelSpec spec = KspWheelSpec.Parse(
                Part(Module("KSPWheelBase"), Module("KSPWheelSteering", "maxSteeringAngle", "20")), Part(saved));
            Assert.Equal(expected, spec.steers.Single().maxDegrees);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(0.5f, 1f)]
        [InlineData(4f, 0.25f)]
        public void WheelsAtRest_AllTakeOneShareOfTheirTravel(float springs, float expected)
            => Assert.Equal((double)expected, KspWheelSpec.RestingCompression(springs), 5);

        // travel 2, offset 0.5, parked at 1 (hanging full out), folding between 0.5 and 0.7.
        [Theory]
        [InlineData(true, false, 1f, 0f, 2.5f)]
        [InlineData(true, false, 1f, 0.25f, 2f)]
        [InlineData(true, true, 1f, 0.25f, 0.5f)]
        [InlineData(false, false, 0f, 0.5f, 2.5f)]
        [InlineData(false, false, 0.6f, 0.5f, 2f)]
        [InlineData(false, false, 0.7f, 0.5f, 1.5f)]
        public void ASuspension_StandsWhereTheLibraryPutsIt(
            bool deployed, bool broken, float fold, float compression, float expected)
            => Assert.Equal((double)expected,
                KspWheelSpec.StrutLength(2f, 0.5f, 1f, 0.5f, 0.7f, deployed, broken, fold, compression), 4);

        [Theory]
        [InlineData(10f, 0f, 0f)]
        [InlineData(10f, 1.7633f, 10f)]
        [InlineData(-10f, -1.7633f, 10f)]
        [InlineData(10f, -10f, -30f)]
        [InlineData(0f, 5f, 30f)]
        [InlineData(0.001f, 0.001f, 0f)]
        public void AWheel_SteersAlongItsPath(float forward, float side, float expected)
            => Assert.Equal((double)expected, GhostPlaybackLogic.KspWheelSteeringDegrees(forward, side, 30f), 2);

        [Fact]
        public void ALockedWheel_NeverSteers() => Assert.Equal(0f, GhostPlaybackLogic.KspWheelSteeringDegrees(5f, 5f, 0f));

        private static Quaternion AboutUp(double degrees)
        {
            double half = degrees * Math.PI / 360.0;
            return new Quaternion(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half));
        }

        [Theory]
        [InlineData(9.0, 0.1f, 1.5708)]
        [InlineData(-9.0, 0.1f, -1.5708)]
        [InlineData(351.0, 0.1f, -1.5708)]
        [InlineData(9.0, 0f, 0.0)]
        public void TheTurnRate_GoesTheShorterWay(double degrees, float dt, double expected)
            => Assert.Equal(expected, GhostPlaybackLogic.YawRateOf(AboutUp(degrees), new Vector3(0f, 1f, 0f), dt), 3);

        [Theory]
        [InlineData(float.NaN, 0.4f, 0.1f, false, 0.4f)]
        [InlineData(0f, 0.4f, 0.1f, true, 0.4f)]
        [InlineData(0f, 0.4f, 0.1f, false, 0.3f)]
        [InlineData(0.4f, 0f, 0.1f, false, 0.1f)]
        [InlineData(0.3f, 0.4f, 0.1f, false, 0.4f)]
        [InlineData(0.3f, 0.4f, 0f, false, 0.3f)]
        public void TheCraft_SettlesOnItsWheelsOverTime(float now, float target, float dt, bool jumped, float expected)
            => Assert.Equal((double)expected, GhostPlaybackLogic.NextKspWheelCompression(now, target, dt, jumped), 4);

        [Fact]
        public void AFoldingLeg_StandsOnlyOnceItsClipIsDone()
        {
            var part = new KspWheelPartGhostInfo { folds = true };
            var fold = new DeployableGhostInfo { currentDeployed = true, transitionActive = true, deployFraction = 0.6f };
            GhostPlaybackLogic.ReadKspWheelDeploy(part, fold);
            Assert.False(part.deployed);
            Assert.Equal(0.6f, part.deployFraction);
            fold.transitionActive = false;
            GhostPlaybackLogic.ReadKspWheelDeploy(part, fold);
            Assert.True(part.deployed);
            Assert.Equal(1f, part.deployFraction);
            GhostPlaybackLogic.ReadKspWheelDeploy(part, null);
            Assert.False(part.deployed);
            GhostPlaybackLogic.ReadKspWheelDeploy(new KspWheelPartGhostInfo(), null);
        }

        [Fact]
        public void TheLinkagesOfAPart_ReadTheLibrarysOwnWords()
        {
            ConfigNode module = Module("KSPWheelConstraints");
            With(module, "CONSTRAINT", "mover", "PistonTop", "target", "PistonBottom", "type", "LOOKLOCK",
                "mainAxis", "0,0,1", "secAxis", "0,1,0");
            With(module, "CONSTRAINT", "mover", "Arm,1", "target", "Hub,2", "type", "ROTATION");
            With(module, "CONSTRAINT", "mover", "A", "target", "B", "type", "LookFree");
            With(module, "CONSTRAINT", "mover", "A", "target", "B");
            List<GhostVisualBuilder.TransformConstraintSpec> specs =
                GhostVisualBuilder.ParseTransformConstraints(Part(Module("KSPWheelBase"), module));

            Assert.Equal(new[]
            {
                GhostTransformConstraintKind.LookLocked, GhostTransformConstraintKind.CopyRotation,
                GhostTransformConstraintKind.LookAtSelfUp, GhostTransformConstraintKind.CopyPosition,
            }, specs.Select(s => s.kind));
            Assert.Equal(1, specs[0].lockedAxis);
            Assert.Equal(0f, specs[0].lockedOffsetDegrees);
            Assert.Equal("Arm", specs[1].moverName);
            Assert.Equal(1, specs[1].moverIndex);
            Assert.Equal("Hub", specs[1].targetName);
            Assert.Equal(2, specs[1].targetIndex);
        }

        [Fact]
        public void TheStockCopyModule_IsReadOnKspWheelParts()
        {
            ConfigNode Copy(params string[] flags) => With(Module("FXModuleConstrainPosition", flags),
                "CONSTRAINFX", "moversName", "Road", "targetName", "Drive");
            List<GhostVisualBuilder.TransformConstraintSpec> Read(params ConfigNode[] modules)
                => GhostVisualBuilder.ParseTransformConstraints(Part(modules));

            var rotationOnly = Read(Module("KSPWheelBase"), Copy("matchRotation", "true", "matchPosition", "false"));
            Assert.Equal(GhostTransformConstraintKind.CopyRotation, rotationOnly.Single().kind);
            Assert.True(rotationOnly.Single().allMovers);
            // Stock copies both when the part says nothing.
            Assert.Equal(2, Read(Module("KSPWheelBase"), Copy()).Count);
        }

        // ConstraintData's own table: (main axis, turn axis) to the offset it adds.
        [Theory]
        [InlineData(0, 0, 1, 1, 0, 0, 0, 0f)]
        [InlineData(0, 1, 0, 1, 0, 0, 0, 90f)]
        [InlineData(0, 0, -1, 0, 1, 0, 1, 180f)]
        [InlineData(1, 0, 0, 0, 1, 0, 1, -90f)]
        [InlineData(-1, 0, 0, 0, 0, 1, 2, -90f)]
        [InlineData(0, -1, 0, 0, 0, 1, 2, 180f)]
        [InlineData(0, 0, 1, 0, 0, 0, -1, 0f)]
        public void ALockedLook_KeepsTheLibrarysOffset(
            int mx, int my, int mz, int sx, int sy, int sz, int axis, float offset)
        {
            Assert.Equal(offset, GhostVisualBuilder.LockedLookOffset(
                new Vector3(mx, my, mz), new Vector3(sx, sy, sz), out int turned));
            Assert.Equal(axis, turned);
        }

        [Theory]
        [InlineData(0, 0f, 1f, 1f, -45.0)]
        [InlineData(1, 1f, 0f, 1f, 45.0)]
        [InlineData(2, 1f, 1f, 0f, -45.0)]
        public void ALockedLook_TurnsToTheTargetsBearing(int axis, float x, float y, float z, double expected)
            => Assert.Equal(expected, GhostPlaybackLogic.LockedLookDegrees(new Vector3(x, y, z), axis), 4);

        [Fact]
        public void ALegIsRecordedByItsBaseModule_AndOnlyWhenThePartFolds()
        {
            ModPartModuleRow row = ModPartModuleTable.RowsOf(KspWheelModule.BaseModuleName).Single();
            Assert.True(row.AppliesTo(new[] { "KSPWheelBase", "KSPWheelAdjustableGear" }));
            Assert.False(row.AppliesTo(new[] { "KSPWheelBase", "KSPWheelTracks" }));
            Assert.True(ModPartModuleTable.TryGetOwningRow(
                new List<string> { "KSPWheelBase", "KSPWheelDeployment" }, 0, ModPartStateFamily.Deploy, false, out _));
            Assert.True(GhostVisualBuilder.IsModPartVisualModuleName("KSPWheelBase"));
        }

        [Fact]
        public void TheSizeAPlayerGaveAWheel_IsThePartsSize()
        {
            GhostPartScaleResult size = GhostPartScale.Resolve(Part(Module("KSPWheelBase", "scale", "1.5")));
            Assert.Equal(GhostPartScaleStatus.Applied, size.Status);
            Assert.Equal(1.5f, size.Factor);
            Assert.Equal(GhostPartScaleStatus.None, GhostPartScale.Resolve(Part(Module("KSPWheelBase", "scale", "1"))).Status);
        }

        [Fact]
        public void OnlyTheMirroredSide_IsBuiltFromItsOwnModel()
        {
            string Key(string clone) => ProceduralPartShape.ShapeKey(ProceduralPartKind.SidedModel, "KF-Track",
                Part(Module("KSPWheelSidedModel", "isClone", clone)));
            Assert.Null(Key("False"));
            Assert.NotNull(Key("True"));
        }

        [Theory]
        [InlineData("BROKEN", true)]
        [InlineData("DEPLOYED", false)]
        public void ABrokenWheelOfTheSnapshot_StartsBroken(string state, bool broken)
        {
            ConfigNode part = Part(Module("KSPWheelBase", "persistentState", state));
            part.AddValue("persistentId", "12345");
            SnapshotPartBaseline baseline = GhostVisualBuilder.TryParseSnapshotPartBaseline(part);
            Assert.Equal(broken, GhostPlaybackLogic.ResolveSnapshotBaselineActions(baseline).wheelDamaged);
        }
    }
}
