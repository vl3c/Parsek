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
    /// What Buffalo 2, DSEV and Airships turn and slide by code (todo WILD-BLUE-MOTIONS): tilting engines,
    /// crane joints and booms, the cargo lift, the rings and the gas turbine, from the recorder's readings to
    /// the ghost's pose. The stand-ins carry the member names and defaults of KerbalActuators 1.9.0,
    /// DSEV 3.35.2 and Airships 2.22.0.
    /// </summary>
    [Collection("Sequential")]
    public class WildBlueMotionTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const string Joint = "WBIRotationController", Boom = "WBITranslationController";
        private const string Ring = "WBICentrifuge", Turbine = "WBIGasTurbine";

        private readonly Planetarium previousPlanetarium;

        public WildBlueMotionTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = _ => { };
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class JointStub : PartModule
        {
            public string rotationMeshName, rotationMeshAxis;
            public float rotationDegPerSec, minRotateAngle, maxRotateAngle;
            public float targetAngle, currentRotationAngle;
            public string state;
            public bool mirrorRotation;
        }

        internal enum BoomState { Locked, MovingForward, MovingBackward }

        private sealed class BoomStub : PartModule
        {
            public string meshTransformName, movementAxis;
            internal BoomState movementState;
            public float velocityMetersPerSec, targetPosition, currentPosition;
        }

        private sealed class LiftStub : PartModule
        {
            public string elevatorTransformName;
            public float maxElevatorSpeed, travelDistance;
        }

        private sealed class RingStub : PartModule
        {
            public int rotationState;
            public string centrifugeName, counterTorqueName, rotationAxis;
            public float rotationsPerMinute, centrifugeAcceleration, counterTorqueSpeedMultiplier;
        }

        private sealed class TurbineStub : PartModule
        {
            public int turbineStateID;
            public string turbineTransformName, turbineAxis;
            public float turbineMinRPS;
        }

        private static JointStub TiltRotor(float min = 0f, float max = 90f)
        {
            var joint = Module<JointStub>(Joint);
            joint.rotationMeshName = "EnginePod";
            joint.rotationMeshAxis = "1,0,0";
            joint.rotationDegPerSec = 15f;
            joint.minRotateAngle = min;
            joint.maxRotateAngle = max;
            joint.state = "Locked";
            return joint;
        }

        private static RingStub HabRing()
        {
            var ring = Module<RingStub>(Ring);
            ring.centrifugeName = "ring";
            ring.counterTorqueName = "counter";
            ring.rotationAxis = "0,1,0";
            ring.rotationsPerMinute = 6f;
            ring.centrifugeAcceleration = 0.5f;
            ring.counterTorqueSpeedMultiplier = 4f;
            return ring;
        }

        private static ModPoseRow Pose(string module) => ModPartModuleTable.RowsOf(module)[0].poses[0];

        private static Side SideOf(bool background, PartModule module)
        {
            Vessel v = MakeVessel("part", module);
            return background ? BackgroundSide(v) : ActiveSide(v);
        }

        private static IEnumerable<(double, float)> Poses(Side side)
        {
            Assert.All(side.Events(), e => Assert.Equal((PartEventType.ModulePoseSet, 0), (e.eventType, e.moduleIndex)));
            return side.Events().Select(e => (e.ut, e.value));
        }

        // ------------------------------------------------------------- both recorders

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATiltingEngine_WritesWhereItGoes_AndWhereItIsStopped(bool background)
        {
            JointStub joint = TiltRotor();
            Side side = SideOf(background, joint);
            side.Poll(1000.0);
            joint.targetAngle = 90f;
            joint.state = "Rotating";
            side.Poll(1010.0);
            joint.currentRotationAngle = 40f;
            side.Poll(1012.7);
            // Stopped on the way, it keeps its old target.
            joint.currentRotationAngle = 60f;
            joint.state = "Locked";
            side.Poll(1014.0);
            side.Poll(1020.0);
            joint.targetAngle = 0f;
            joint.state = "Rotating";
            side.Poll(1030.0);
            // Down to 0 is written as -360.
            Assert.Equal(new[] { (1010.0, 90f), (1014.0, 60f - 360f), (1030.0, -360f) }, Poses(side));
        }

        // The window's button moves the target a little every frame.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AHeldButton_WritesSteps_AndTheEnd(bool background)
        {
            var boom = Module<BoomStub>(Boom);
            boom.meshTransformName = "Boom";
            boom.movementState = BoomState.MovingForward;
            Side side = SideOf(background, boom);
            side.Poll(1000.0);
            for (int i = 1; i <= 100; i++)
            {
                boom.targetPosition = i * 0.01f;
                boom.currentPosition = boom.targetPosition - 0.005f;
                side.Poll(1010.0 + i * 0.02);
            }
            boom.movementState = BoomState.Locked;
            boom.currentPosition = 1f;
            side.Poll(1020.0);
            side.Poll(1021.0);
            (double ut, float value)[] poses = Poses(side).ToArray();
            Assert.InRange(poses.Length, 3, 8);
            Assert.InRange(poses.Last().value, 0.999f, 1.001f);
        }

        [Fact]
        public void AFreeJoint_ACranesLastStep_AndALift_AreCloseEnoughToRest()
        {
            JointStub free = TiltRotor(-1f, -1f);
            Side side = SideOf(false, free);
            // 359.99 is a hundredth from rest.
            free.currentRotationAngle = 359.9995f;
            side.Poll(1010.0);
            Assert.Empty(side.Events());
            free.targetAngle = 350f;
            free.state = "Rotating";
            side.Poll(1020.0);
            side.Poll(1021.0);
            Assert.Equal(-10f, Assert.Single(side.Events()).value);
        }

        [Theory]
        // A tilt rotor (0 to 90) and a ducted fan (270 up through 0 to 90).
        [InlineData(0f, 90f, 0f, 90f, true)]
        [InlineData(90f, 0f, 0f, 90f, false)]
        [InlineData(0f, 90f, 270f, 90f, true)]
        [InlineData(0f, 270f, 270f, 90f, false)]
        [InlineData(270f, 90f, 270f, 90f, true)]
        [InlineData(90f, 270f, 270f, 90f, false)]
        // Free: the short way.
        [InlineData(10f, 350f, -1f, -1f, false)]
        [InlineData(350f, 10f, -1f, -1f, true)]
        [InlineData(10f, 170f, -1f, -1f, true)]
        public void ItTurnsTheWayTheModuleDoes(float from, float to, float min, float max, bool up)
            => Assert.Equal(up, ModPartPoses.TurnsUp(from, to, min, max));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARingAndATurbine_WriteStartAndStop(bool background)
        {
            RingStub ring = HabRing();
            Side side = SideOf(background, ring);
            side.Poll(1000.0);
            // 0 off, 1 not running, 2 starting, 3 at speed, 4 stopping.
            int[] states = { 1, 2, 3, 4, 0 };
            for (int i = 0; i < states.Length; i++)
            {
                ring.rotationState = states[i];
                side.Poll(1010.0 + i);
            }
            Assert.Equal(new[] { 1011.0, 1013.0 }, side.Events().Select(e => e.ut));
            Assert.Equal(2, side.Events().Select(e => e.eventType).Distinct().Count());

            var turbine = Module<TurbineStub>(Turbine);
            Side other = SideOf(background, turbine);
            other.Poll(1000.0);
            turbine.turbineStateID = 1;
            other.Poll(1010.0);
            Assert.Single(other.Events());
        }

        // ------------------------------------------------------------- start states

        // A loaded module starts from where it stood, also when it was on its way.
        [Fact]
        public void TheSavedPart_StandsWhereItIs()
        {
            ConfigNode saved = Node("MODULE", "name=" + Joint + "|targetAngle=90|currentRotationAngle=60|state=Rotating");
            Assert.Equal(60f, ModPartPoses.ReadSaved(Pose(Joint), saved));
        }

        // A recording that starts on the way: the seed is the snapshot's place, and the way on is an event,
        // to rest too, which has no seed of its own.
        [Theory]
        [InlineData(0f, -360f)]
        [InlineData(90f, 90f)]
        public void AStartOnTheWay_IsSeededWhereItStands_AndGoesOn(float target, float value)
        {
            JointStub joint = TiltRotor();
            joint.currentRotationAngle = 45f;
            joint.targetAngle = target;
            joint.state = "Rotating";
            var sets = new PartTrackingSets();
            ModPartModulePoll.SeedPart(MakeVessel("part", joint).parts[0], sets, "Test");
            KeyValuePair<ulong, float> seeded = Assert.Single(sets.modPoseTargets);
            Assert.Equal(45f, seeded.Value);
            ModPartPoseEntry entry = Assert.Single(
                ModPartPoses.BuildEntries(joint, ModPartModuleTable.RowsOf(Joint)[0], out _));
            PartEvent? evt = ModPartPoses.CheckTarget(
                entry, ModPartPoses.Read(entry, joint), Pid, "part", sets.modPoseTargets, 1000.02);
            Assert.Equal(value, evt.Value.value);
        }

        // StopMoving leaves the boom's status text at "Moving".
        [Fact]
        public void AStoppedBoom_StandsWhereItStopped()
        {
            var boom = Module<BoomStub>(Boom);
            boom.meshTransformName = "Boom";
            Side side = SideOf(false, boom);
            boom.targetPosition = 4.5f;
            boom.movementState = BoomState.MovingForward;
            side.Poll(1010.0);
            boom.currentPosition = 2f;
            boom.movementState = BoomState.Locked;
            side.Poll(1012.0);
            Assert.Equal(new[] { (1010.0, 4.5f), (1012.0, 2f) }, Poses(side));
        }

        // ------------------------------------------------------------- the ghost

        private static ModPoseGhostInfo RoundPose(double at) => new ModPoseGhostInfo
        {
            partPersistentId = Pid, round = true, unitsPerSecond = 10.0, segmentStartValue = at, target = at,
        };

        [Theory]
        [InlineData(0.0, 90f, 1.0, 10.0)]
        [InlineData(0.0, -90f, 1.0, -10.0)]
        [InlineData(300.0, 60f, 7.0, 10.0)]
        [InlineData(60.0, -60f, 7.0, -10.0)]
        // Behind an earlier step it goes back the short way, not round.
        [InlineData(95.0, 90f, 0.2, 93.0)]
        public void TheGhost_GoesRoundTheRecordedWay(double from, float value, double after, double expected)
        {
            ModPoseGhostInfo p = RoundPose(from);
            GhostPlaybackLogic.SendModPose(p, value, 100.0, snap: false);
            Assert.Equal(0.0, ModPartPoses.Apart(new ModPoseRow { round = true },
                GhostPlaybackLogic.ModPoseValueAt(p, 100.0 + after), expected), 3);
            Assert.Equal(ModPartPoses.Round(value), GhostPlaybackLogic.ModPoseValueAt(p, 200.0), 3);
        }

        // The real joint went from 0 up to 180 and was stopped at 90, which is written as coming down on it.
        [Theory]
        [InlineData(2.25, 1.0, 32.5)]
        [InlineData(12.0, 1.0, 110.0)]
        // The same across 0: from 300 up to 60, stopped at 10.
        [InlineData(-1.0, 1.0, 340.0)]
        public void AStopOnTheWay_IsReachedStraight_FromEitherSide(double sent, double after, double expected)
        {
            bool across = sent < 0.0;
            ModPoseGhostInfo p = RoundPose(across ? 300.0 : 0.0);
            GhostPlaybackLogic.SendModPose(p, across ? 60f : 180f, 100.0, snap: false);
            double ut = 100.0 + (across ? 3.0 : sent);
            GhostPlaybackLogic.SendModPose(p, across ? 10f - 360f : -270f, ut, snap: false);
            Assert.Equal(0.0, ModPartPoses.Apart(new ModPoseRow { round = true },
                GhostPlaybackLogic.ModPoseValueAt(p, ut + after), expected), 3);
            Assert.Equal(across ? 10.0 : 90.0, GhostPlaybackLogic.ModPoseValueAt(p, ut + 60.0), 3);
        }

        [Fact]
        public void AShift_GoesPastOneMetre_BothWays()
        {
            var p = new ModPoseGhostInfo
            {
                slides = true, inMetres = true, fromPosition = new Vector3(1f, 0f, 0f), toPosition = new Vector3(1f, 2f, 0f),
            };
            Assert.InRange(GhostPlaybackLogic.ModPosePosition(p, 3.0).y, 5.999f, 6.001f);
            Assert.InRange(GhostPlaybackLogic.ModPosePosition(p, -0.5).y, -1.001f, -0.999f);
        }

        [Fact]
        public void ARingAndItsCounterweight_TurnByTheConfig()
        {
            ModSpinBodyRow[] bodies = ModPartModuleTable.RowsOf(Ring)[0].spinBodies;
            GhostVisualBuilder.ResolveSpinBody(bodies[0], HabRing(), out Vector3 axis, out float rate, out float ramp);
            Assert.Equal((1f, 36f, 9f), (axis.y, rate, ramp));
            GhostVisualBuilder.ResolveSpinBody(bodies[1], HabRing(), out _, out rate, out ramp);
            Assert.Equal((-144f, 144f), (rate, ramp));

            var turbine = Module<TurbineStub>(Turbine);
            turbine.turbineAxis = "0,-1,0";
            turbine.turbineMinRPS = 3f;
            GhostVisualBuilder.ResolveSpinBody(
                ModPartModuleTable.RowsOf(Turbine)[0].spinBodies[0], turbine, out axis, out rate, out ramp);
            Assert.Equal((-1f, 150f, 0f), (axis.y, rate, ramp));
        }

        [Theory]
        [InlineData("1, 0,0", true)]
        [InlineData("1;0;0", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void AnAxis_IsReadFromText(string text, bool expected)
        {
            JointStub joint = TiltRotor();
            joint.rotationMeshAxis = text;
            Assert.Equal(expected, ModPartMember.TryReadVector(joint, "rotationMeshAxis", out Vector3 axis));
            Assert.Equal(expected ? 1f : 0f, axis.x);
        }

        // ------------------------------------------------------------- doors and rails

        private static string Shows(GhostSwitchPlan plan, params string[] names)
        {
            // In the order the ghost applies them: a later rule has the last word on an object.
            var hidden = new HashSet<string>();
            foreach (MeshSwitchRule rule in plan.Meshes)
            {
                rule.Split(names.Contains, out List<string> hide, out List<string> show);
                hidden.UnionWith(hide);
                hidden.ExceptWith(show);
            }
            return string.Join(",", names.Where(n => !hidden.Contains(n)));
        }

        [Theory]
        [InlineData("variantIndex=1|variantApplied=True", "Hatch,frame")]
        [InlineData("variantIndex=1|variantApplied=False", "Ramp,frame")]
        [InlineData("", "Ramp,frame")]
        [InlineData("variantIndex=7|variantApplied=True", "Ramp,Hatch,frame")]
        public void ACargoBay_ShowsTheDoorsItWasBuiltWith(string saved, string expected)
        {
            ConfigNode config = Node("MODULE", "name=WBIModulePartSubvariants|baseVariant=ramp",
                Node("VARIANT", "name=ramp", Node("GAMEOBJECTS", "Ramp=true|Hatch=false")),
                Node("VARIANT", "name=hatch", Node("GAMEOBJECTS", "Ramp=False|Hatch=True")));
            Assert.Equal(expected, Shows(GhostMeshSwitches.Resolve(
                Part(config), Part(Node("MODULE", "name=WBIModulePartSubvariants|" + saved))), "Ramp", "Hatch", "frame"));
        }

        // catches: the second selector of a cargo bay read by its own list (lane PP-160: the real one changes
        // the doors again and never hides an end cap).
        [Theory]
        [InlineData("variantIndex=0|variantApplied=False", "Ramp,Cap")]
        [InlineData("variantIndex=1|variantApplied=True", "Hatch,Cap")]
        public void ASecondChoiceOfAPart_ReadsTheFirstOnesList(string saved, string expected)
        {
            ConfigNode config = Part(
                Node("MODULE", "name=WBIModulePartSubvariants|baseVariant=ramp",
                    Node("VARIANT", "name=ramp", Node("GAMEOBJECTS", "Ramp=true|Hatch=false")),
                    Node("VARIANT", "name=hatch", Node("GAMEOBJECTS", "Ramp=false|Hatch=true"))),
                Node("MODULE", "name=WBIModulePartSubvariants|baseVariant=noCap",
                    Node("VARIANT", "name=noCap", Node("GAMEOBJECTS", "Cap=false")),
                    Node("VARIANT", "name=cap", Node("GAMEOBJECTS", "Cap=true"))));
            Assert.Equal(expected, Shows(GhostMeshSwitches.Resolve(config, Part(
                Node("MODULE", "name=WBIModulePartSubvariants|variantIndex=0|variantApplied=True"),
                Node("MODULE", "name=WBIModulePartSubvariants|" + saved))), "Ramp", "Hatch", "Cap"));
        }

        [Theory]
        [InlineData("", "deck")]
        [InlineData("isVisible=False", "deck")]
        [InlineData("isVisible=True", "one,two,deck")]
        public void ANameTag_ShowsOnlyWhenSwitchedOn(string saved, string expected)
        {
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(
                Part(Node("MODULE", "name=WBINameTag|nameTagTransforms=one;two")),
                Part(Node("MODULE", "name=WBINameTag|nameTagURL=Squad/Flags/default|" + saved)));
            Assert.Equal(expected, Shows(plan, "one", "two", "deck"));
            Assert.Equal(new[] { "one", "two" }, plan.Textures.Select(t => t.ObjectName));
            Assert.All(plan.Textures, t => Assert.Equal(("_MainTex", "Squad/Flags/default"), (t.ShaderProperty, t.TexturePath)));
        }

        // ------------------------------------------------------------- the mod Decals

        private static ConfigNode Mk33WingConfig() => Node("MODULE", "name=WBIMeshSwitcher|baseVariant=tilesWhite",
            Node("VARIANT", "name=darkWing", Node("GAMEOBJECTS", "wingMesh=true|tilesLeft=false|tilesRight=false")),
            Node("VARIANT", "name=tilesLeft", Node("GAMEOBJECTS", "wingMesh=false|tilesLeft=true|tilesRight=false")),
            Node("VARIANT", "name=tilesWhite", Node("GAMEOBJECTS", "wingMesh=false|tilesLeft=false|tilesRight=true")));

        // catches: an Mk-33 wing with every tile set at once. The mod starts at the first set, whatever the config's base is.
        [Theory]
        [InlineData("", "wingMesh,other")]
        [InlineData("selectedIndex=-1", "wingMesh,other")]
        [InlineData("selectedIndex=1", "tilesLeft,other")]
        [InlineData("selectedIndex=2", "tilesRight,other")]
        [InlineData("selectedIndex=3", "wingMesh,tilesLeft,tilesRight,other")]
        public void AWingWithTileSets_ShowsTheChosenOne(string saved, string expected)
        {
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(
                Part(Mk33WingConfig()), Part(Node("MODULE", "name=WBIMeshSwitcher|" + saved)));
            Assert.Equal(expected, Shows(plan, "wingMesh", "tilesLeft", "tilesRight", "other"));
            Assert.All(plan.Meshes, m => Assert.False(m.EveryMatch));
        }

        [Fact]
        public void ASecondTileSwitch_TakesTheFirstOnesSets()
            => Assert.Equal("tilesRight", Shows(GhostMeshSwitches.Resolve(
                Part(Mk33WingConfig(), Node("MODULE", "name=WBIMeshSwitcher",
                    Node("VARIANT", "name=a", Node("GAMEOBJECTS", "tilesRight=false")))),
                Part(Node("MODULE", "name=WBIMeshSwitcher|selectedIndex=0"),
                    Node("MODULE", "name=WBIMeshSwitcher|selectedIndex=2"))), "wingMesh", "tilesLeft", "tilesRight"));

        // catches: the decals of a wing drawn although they are switched off, or in the model's own picture.
        [Theory]
        [InlineData("isVisible=True", "leftFlag,rightFlag,hull")]
        [InlineData("isVisible=False", "hull")]
        [InlineData("", "leftFlag,rightFlag,hull")]
        public void ADecal_ShowsWhenSwitchedOnWithItsPicture(string saved, string expected)
        {
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(
                Part(Node("MODULE", "name=WBIDecal|decalTransforms=leftFlag;rightFlag|isVisible=true")),
                Part(Node("MODULE", "name=WBIDecal|decalURL=Squad/Flags/default|" + saved)));
            Assert.Equal(expected, Shows(plan, "leftFlag", "rightFlag", "hull"));
            Assert.Equal(new[] { "leftFlag", "rightFlag" }, plan.Textures.Select(t => t.ObjectName));
            Assert.All(plan.Textures, t => Assert.Equal(("_MainTex", "Squad/Flags/default"), (t.ShaderProperty, t.TexturePath)));
            Assert.All(plan.Meshes, m => Assert.True(m.EveryMatch));
        }

        private sealed class DecalStub : PartModule
        {
            public bool isVisible = true;
            public string decalTransforms = "leftFlag;rightFlag";
        }

        [Fact]
        public void ADecalSwitchedInFlight_IsOnePoseOverAllItsObjects()
        {
            var decal = Module<DecalStub>(ModPartModuleTable.DecalsDecal);
            decal.isVisible = true;
            decal.decalTransforms = "leftFlag;rightFlag";
            ModPoseRow row = ModPartModuleTable.RowsOf(ModPartModuleTable.DecalsDecal).Single().poses.Single();
            Assert.False(row.firstMatch);
            Assert.False(row.automatic);
            Assert.Equal(new[] { "", "leftFlag+rightFlag" }, ModPartPoses.ModuleGroups(row, decal).Select(g => string.Join("+", g)));
            Assert.Equal(1f, ModPartPoses.ParseTarget(ModPartMember.ReadText(decal, row.targetField)));
            Assert.Equal(0f, ModPartPoses.ReadSaved(row, Node("MODULE", "name=WBIDecal|isVisible=False")));
        }

        private sealed class NameTagStub : PartModule
        {
            public bool isVisible;
            public string nameTagTransforms;
        }

        [Fact]
        public void ANameTagSwitchedInFlight_IsOnePoseOverAllItsObjects()
        {
            var tag = Module<NameTagStub>(ModPartModuleTable.WildBlueNameTag);
            tag.nameTagTransforms = "one;two";
            ModPoseRow row = ModPartModuleTable.RowsOf(ModPartModuleTable.WildBlueNameTag).Single().poses.Single();
            Assert.False(row.firstMatch);
            Assert.Equal(new[] { "", "one+two" }, ModPartPoses.ModuleGroups(row, tag).Select(g => string.Join("+", g)));
            Assert.Equal(0f, ModPartPoses.ParseTarget(ModPartMember.ReadText(tag, row.targetField)));
            tag.isVisible = true;
            Assert.Equal(1f, ModPartPoses.ParseTarget(ModPartMember.ReadText(tag, row.targetField)));
        }

        // ------------------------------------------------------------- clips

        private static Quaternion Turned(float degrees)
        {
            double half = degrees * Math.PI / 360.0;
            return new Quaternion(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half));
        }

        private static ConverterLoopPose At(float height, float turn, float size = 1f) => new ConverterLoopPose
        {
            pos = new Vector3(0f, height, 0f), rot = Turned(turn), scale = new Vector3(size, size, size),
        };

        // catches: the dish of the AE-35, which its deploy clip raises, pulled down again by the clip that turns it.
        [Fact]
        public void AClipThatTurns_LeavesTheHeightAlone()
        {
            ConverterLoopPose[] round = { At(2f, 0f), At(2f, 90f), At(2f, 180f), At(2f, 270f) };
            // Moved aside, the transform kept its height and size and got its angle back.
            Assert.Equal(LoopChannels.Rotation, GhostVisualBuilder.WrittenChannels(round, At(3f, 270f, 2f)));
            // A height the clip holds is written too.
            Assert.Equal(LoopChannels.Rotation | LoopChannels.Position,
                GhostVisualBuilder.WrittenChannels(round, At(2f, 270f, 2f)));
            ConverterLoopPose[] stroke = { At(2f, 0f), At(3f, 0f) };
            Assert.Equal(LoopChannels.Position, GhostVisualBuilder.WrittenChannels(stroke, At(4f, 40f, 2f)));
        }

        [Theory]
        [InlineData("Deploy", true)]
        [InlineData("Open", true)]
        [InlineData("Inflate", false)]
        public void AClip_IsNamedAnywhereInTheConfig(string clip, bool expected)
            => Assert.Equal(expected, GhostVisualBuilder.NamesClip(
                Part(Node("MODULE", "name=ModuleAnimateGeneric|animationName=Deploy", Node("STATE", "clips=Lift;Open"))), clip));

        // catches: a reactor whose glow is a clip of DSEV's own animation class staying dark.
        [Theory]
        [InlineData("WBIModuleDSEVAnimated")]
        [InlineData("ModuleAnimateGenericSFX")]
        [InlineData("WBIModuleAnimateGenericExtended")]
        public void AnAnimationClassOfTheirOwn_ReadsAsStocks(string name)
        {
            ConfigNode config = Part(Node("MODULE", "name=" + name + "|animationName=FusionLights"));
            ConfigNode saved = Part(Node("MODULE", "name=" + name + "|animTime=1|animSwitch=False"));
            AnimationRestCandidate clip = Assert.Single(GhostVisualBuilder.CollectAnimationRestCandidates(config, saved));
            Assert.Equal(("FusionLights", 1f), (clip.animationName, clip.restNormalizedTime));
            Assert.True(GhostVisualBuilder.IsAnimateGenericDeployColorClip(clip.moduleName, "FusionLights", "FusionLights"));
            Assert.True(GhostVisualBuilder.TryParseSnapshotPartBaseline(saved).animateGenericDeployed);
        }

        [Theory]
        [InlineData("isVisible=True|isReversed=False", "left,pole")]
        [InlineData("isVisible=True|isReversed=True", "reversed,pole")]
        // The mod's own start draws one of the two again.
        [InlineData("isVisible=False|isReversed=False", "left")]
        public void AFlagWithTwoSides_DrawsTheChosenOne(string saved, string expected)
        {
            ConfigNode config = Node("MODULE", "name=WBIModuleDecal|decalTransforms=left;reversed;pole|"
                + "normalDecalTransformName=left|reversedDecalTransformName=reversed");
            Assert.Equal(expected, Shows(GhostMeshSwitches.Resolve(
                Part(config), Part(Node("MODULE", "name=WBIModuleDecal|" + saved))), "left", "reversed", "pole"));
        }

        [Fact]
        public void ALogoOfItsOwnButton_KeepsItsStateAndPicture()
        {
            GhostSwitchPlan plan = GhostMeshSwitches.Resolve(
                Part(Node("MODULE", "name=WBIModuleDecal|decalTransforms=mid|isVisible=true"),
                    Node("MODULE", "name=WBIModuleDecal|decalTransforms=front|isVisible=false")),
                Part(Node("MODULE", "name=WBIModuleDecal|isVisible=False"),
                    Node("MODULE", "name=WBIModuleDecal|isVisible=True|decalURL=Squad/Flags/default")));
            Assert.Equal("front", Shows(plan, "mid", "front"));
            TextureSwitchRule picture = Assert.Single(plan.Textures);
            Assert.Equal("front", picture.ObjectName);
            Assert.Equal("_MainTex", picture.ShaderProperty);
            Assert.Equal("Squad/Flags/default", picture.TexturePath);
            Assert.False(picture.IsNormalMap);
        }

        [Theory]
        [InlineData("currentOptionIndex=0", "Hollow,other")]
        [InlineData("currentOptionIndex=1", "Tank,Solid,other")]
        [InlineData("currentOptionIndex=-1", "Tank,Solid,other")]
        [InlineData("", "Tank,Solid,other")]
        public void AHexTruss_ShowsItsChosenFilling(string saved, string expected)
        {
            ConfigNode config = Node("MODULE", "name=WBIHexTruss|objects=Tank;Hollow;Solid|defaultOption=Fuel",
                Node("OPTION", "name=Open|meshes=Hollow"), Node("OPTION", "name=Fuel|meshes=Tank;Solid"));
            Assert.Equal(expected, Shows(GhostMeshSwitches.Resolve(
                Part(config), Part(Node("MODULE", "name=WBIHexTruss|" + saved))), "Tank", "Hollow", "Solid", "other"));
        }

        [Theory]
        [InlineData("showBracing=True|showClosedMesh=False", "Open,Bracing")]
        [InlineData("showBracing=False|showClosedMesh=True", "Closed")]
        public void AHexPort_ShowsItsBodyAndBracing(string saved, string expected)
        {
            ConfigNode config = Node("MODULE", "name=ModuleHexPort|objects=Open;Closed;Bracing|bracingObject=Bracing"
                + "|openMeshObject=Open|closedMeshObject=Closed");
            Assert.Equal(expected, Shows(GhostMeshSwitches.Resolve(
                Part(config), Part(Node("MODULE", "name=ModuleHexPort|" + saved))), "Open", "Closed", "Bracing"));
        }

        [Fact]
        public void TheLiftsRailings_AreHidden()
            => Assert.Equal("floor", Shows(GhostMeshSwitches.Resolve(
                Part(Node("MODULE", "name=WBIElevator|railingsTransformName=rails")),
                Part(Node("MODULE", "name=WBIElevator|x=y"))), "rails", "floor"));

        private static ConfigNode Part(params ConfigNode[] modules)
        {
            var part = new ConfigNode("PART");
            foreach (ConfigNode module in modules) part.AddNode(module);
            return part;
        }

        private static ConfigNode Node(string name, string values, params ConfigNode[] children)
        {
            var node = new ConfigNode(name);
            foreach (string pair in values.Split('|'))
                if (pair.Contains("=")) node.AddValue(pair.Split('=')[0], pair.Split('=')[1]);
            foreach (ConfigNode child in children) node.AddNode(child);
            return node;
        }
    }
}
