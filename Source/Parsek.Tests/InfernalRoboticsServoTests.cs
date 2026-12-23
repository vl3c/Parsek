using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Infernal Robotics servos (ModuleIRServo_v3, 3.1.22). Its servo part moves against its
    /// parent and it rebuilds every joint straight on load, moving the commanded position into a
    /// correction, so a single saved field is never the joint's pose. These cells pin the number
    /// Parsek records, that a load does not change it, and which parts ride the joint.
    /// </summary>
    [Collection("Sequential")]
    public class InfernalRoboticsServoTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public InfernalRoboticsServoTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static InfernalRoboticsServoState State(bool swap, float commanded, float c0, float c1)
            => new InfernalRoboticsServoState
            { swap = swap, isRotational = true, commandedPosition = commanded, correction0 = c0, correction1 = c1 };

        /// <summary>The mod's own Initialize1 (no lock offset): the joint is rebuilt straight.</summary>
        private static InfernalRoboticsServoState Rebuild(InfernalRoboticsServoState s)
        {
            if (s.swap) s.correction0 += s.commandedPosition;
            else s.correction1 += s.commandedPosition;
            s.commandedPosition = 0f;
            return s;
        }

        private static ConfigNode Module(bool swap, float commanded, float c0, float c1)
        {
            var module = new ConfigNode("MODULE");
            module.AddValue("name", InfernalRoboticsServo.ServoModuleName);
            module.AddValue("swap", swap.ToString());
            module.AddValue("commandedPosition", commanded.ToString("R", CultureInfo.InvariantCulture));
            module.AddValue("correction_0", c0.ToString("R", CultureInfo.InvariantCulture));
            module.AddValue("correction_1", c1.ToString("R", CultureInfo.InvariantCulture));
            return module;
        }

        private static FakeModuleFieldValues Live(bool swap, bool rotational, float commanded, float c0, float c1)
            => new FakeModuleFieldValues()
                .WithBool("swap", swap).WithBool("isRotational", rotational)
                .WithFloat("commandedPosition", commanded)
                .WithFloat("correction_0", c0).WithFloat("correction_1", c1);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALoadThatRebuildsTheJointChangesNoPose(bool swap)
        {
            InfernalRoboticsServoState flown = State(swap, 35f, 10f, 5f);
            InfernalRoboticsServoState loaded = Rebuild(flown);

            Assert.Equal(flown.JointValue, loaded.JointValue, 0.001f);
            Assert.Equal(flown.FixedMeshCorrection, loaded.FixedMeshCorrection, 0.001f);
            Assert.Equal(flown.MovingMeshCorrection, loaded.MovingMeshCorrection, 0.001f);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheCommandedMoveMovesThePartTheSameWayTheModDoes(bool swap)
        {
            // UpdatePosition turns the part by +delta about its axis, swapped or not.
            InfernalRoboticsServoState before = State(swap, 10f, 3f, 7f);
            InfernalRoboticsServoState after = State(swap, 30f, 3f, 7f);

            Assert.Equal(20f, (after.JointValue - before.JointValue) * before.PartDirection, 0.001f);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheParentHalfStaysWithTheParentAndTheOtherHalfWithThePart(bool swap)
        {
            InfernalRoboticsServoState before = State(swap, 10f, 3f, 7f);
            InfernalRoboticsServoState after = State(swap, 30f, 3f, 7f);

            // The part went +20 about the axis; a half drawn back by 20 more has not moved.
            float drawnBack = before.ParentHalfCorrection(after.JointValue)
                - before.ParentHalfCorrection(before.JointValue);
            Assert.Equal(20f, drawnBack, 0.001f);
            Assert.Equal(before.OwnHalfCorrection, after.OwnHalfCorrection, 0.001f);
            // Which half that is: fixedMesh unless the servo hangs by its moving half.
            Assert.Equal(swap ? after.MovingMeshCorrection : after.FixedMeshCorrection,
                before.ParentHalfCorrection(after.JointValue), 0.001f);
        }

        [Theory]
        [InlineData(true, 0.5f)]
        [InlineData(false, 0.01f)]
        public void TheRecorderReadsTheJointValue(bool rotational, float deadband)
        {
            Assert.True(FlightRecorder.TryClassifyRoboticPositionFromFieldValues(
                Live(false, rotational, 1.5f, 0.25f, 2f), InfernalRoboticsServo.ServoModuleName,
                out float value, out float band, out string source));

            Assert.Equal(3.25f, value, 0.001f);
            Assert.Equal(deadband, band);
            Assert.Equal(InfernalRoboticsServo.JointValueSource, source);
        }

        [Fact]
        public void AServoWithAFieldMissingIsNotRecordedFromTheRest()
        {
            var fields = new FakeModuleFieldValues()
                .WithBool("swap", false).WithBool("isRotational", true)
                .WithFloat("commandedPosition", 20f).WithFloat("correction_0", 0f);

            Assert.False(FlightRecorder.TryClassifyRoboticPositionFromFieldValues(
                fields, InfernalRoboticsServo.ServoModuleName, out _, out _, out string source));
            Assert.Null(source);
        }

        [Fact]
        public void TheSnapshotPoseIsTheValueTheRecorderWouldRecord()
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", "IR.Pivotron");
            part.AddValue("persistentId", "77");
            part.AddNode(Module(true, 12f, 30f, 5f));

            SnapshotPartBaseline baseline = PartStateSeeder.TryParseSnapshotPartBaseline(part);

            SnapshotRoboticPose pose = Assert.Single(baseline.roboticPoses);
            Assert.Equal(0, pose.ordinal);
            Assert.Equal(InfernalRoboticsServo.ServoModuleName, pose.moduleName);
            FlightRecorder.TryClassifyRoboticPositionFromFieldValues(
                Live(true, true, 12f, 30f, 5f), InfernalRoboticsServo.ServoModuleName,
                out float recorded, out _, out _);
            Assert.Equal(recorded, pose.value, 0.001f);
            Assert.Equal(-37f, pose.value, 0.001f);
        }

        [Theory]
        [InlineData("commandedPosition", "NaN")]
        [InlineData("correction_1", "x")]
        [InlineData("swap", "maybe")]
        public void AnUnreadableSaveGivesNoPose(string key, string text)
        {
            ConfigNode module = Module(false, 1f, 2f, 3f);
            module.SetValue(key, text);
            Assert.False(InfernalRoboticsServo.TryReadSaved(module, out _));
        }

        // ----- which parts ride the joint -----

        private static ConfigNode Part(int index, int parent, params string[] attN)
        {
            var part = new ConfigNode("PART");
            part.AddValue("persistentId", (100 + index).ToString(CultureInfo.InvariantCulture));
            part.AddValue("parent", parent.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < attN.Length; i++) part.AddValue("attN", attN[i]);
            return part;
        }

        private static Dictionary<uint, uint> Map(List<ServoFollowerLink> links)
            => links.ToDictionary(l => l.followerPid, l => l.servoPid);

        [Fact]
        public void TheServoPartAndEverythingBelowItRidesItsJoint()
        {
            // 0 pod > 1 IR servo > 2 tank > 3 IR servo > 4 claw, and 5 hung on servo 1's base side.
            var parts = new[]
            {
                Part(0, 0), Part(1, 0, "bottom, 0", "top, 2", "bottom, 5"), Part(2, 1), Part(3, 2), Part(4, 3), Part(5, 1),
            };
            ServoFollowerPlan plan = ServoFollowerPlanner.Resolve(parts, new Dictionary<int, ServoAttachConfig>
            { { 1, ServoAttachConfig.ForWholePart() }, { 3, ServoAttachConfig.ForWholePart() } });

            Dictionary<uint, uint> riders = Map(plan.links);
            Assert.Equal(5, riders.Count);
            Assert.Equal(101u, riders[101]);
            Assert.Equal(101u, riders[102]);
            Assert.Equal(101u, riders[105]);
            Assert.Equal(103u, riders[103]);
            Assert.Equal(103u, riders[104]);
            ServoFollowerLink carried = Assert.Single(plan.carriedJointLinks);
            Assert.Equal(103u, carried.followerPid);
            Assert.Equal(101u, carried.servoPid);
            Assert.Empty(plan.invertedServoPids);
        }

        [Fact]
        public void AServoThatIsTheRootPartCarriesNothing()
        {
            var parts = new[] { Part(0, 0), Part(1, 0) };
            ServoFollowerPlan plan = ServoFollowerPlanner.Resolve(parts,
                new Dictionary<int, ServoAttachConfig> { { 0, ServoAttachConfig.ForWholePart() } });
            Assert.Empty(plan.links);
            Assert.Empty(plan.carriedJointLinks);
        }

        [Fact]
        public void BreakingGroundAndInfernalServosNestEitherWay()
        {
            // 0 pod > 1 stock hinge (top) > 2 IR servo > 3 stock hinge (top) > 4 panel.
            var parts = new[]
            {
                Part(0, 0), Part(1, 0, "bottom, 0", "top, 2"), Part(2, 1),
                Part(3, 2, "bottom, 2", "top, 4"), Part(4, 3),
            };
            ServoAttachConfig hinge = ServoAttachConfig.FromFieldStrings("top", null);
            ServoFollowerPlan plan = ServoFollowerPlanner.Resolve(parts, new Dictionary<int, ServoAttachConfig>
            { { 1, hinge }, { 2, ServoAttachConfig.ForWholePart() }, { 3, hinge } });

            Dictionary<uint, uint> riders = Map(plan.links);
            Assert.Equal(3, riders.Count);
            Assert.Equal(102u, riders[102]);
            Assert.Equal(102u, riders[103]);
            Assert.Equal(103u, riders[104]);
            ServoFollowerLink carried = Assert.Single(plan.carriedJointLinks);
            Assert.Equal(102u, carried.followerPid);
            Assert.Equal(101u, carried.servoPid);
        }

        // ----- the part size -----

        private static ConfigNode Sized(string factor)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", "IR.Size." + factor);
            part.AddValue("persistentId", "9");
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", "ModuleIRVariant");
            module.AddValue("variantIndex", "1");
            if (factor != null) module.AddValue("currentFactor", factor);
            return part;
        }

        [Theory]
        [InlineData("0.5", (int)GhostPartScaleStatus.Applied, 0.5f)]
        [InlineData("1", (int)GhostPartScaleStatus.None, 1f)]
        [InlineData(null, (int)GhostPartScaleStatus.None, 1f)]
        [InlineData("-2", (int)GhostPartScaleStatus.Rejected, 1f)]
        public void TheChosenPartSizeIsRead(string saved, int status, float factor)
        {
            GhostPartScaleResult size = GhostPartScale.Resolve(Sized(saved));
            Assert.Equal((GhostPartScaleStatus)status, size.Status);
            Assert.Equal(factor, size.Factor);
            Assert.Equal(GhostPartScaleFork.Unknown, size.Fork);
            Assert.Equal(size.Status == GhostPartScaleStatus.Rejected,
                logLines.Any(l => l.Contains("[GhostVisual]") && l.Contains("saved ModuleIRVariant size rejected")));
        }

        // TweakScale Rescaled adds its module to every Infernal Robotics part and saves 1 on one the
        // player never resized.
        [Theory]
        [InlineData("0.25", "1", (int)GhostPartScaleStatus.Applied, 0.25f)]
        [InlineData("0.25", "2", (int)GhostPartScaleStatus.Applied, 0.5f)]
        [InlineData("1", "2", (int)GhostPartScaleStatus.Applied, 2f)]
        [InlineData("0.5", "2", (int)GhostPartScaleStatus.None, 1f)]
        [InlineData("1", "1", (int)GhostPartScaleStatus.None, 1f)]
        [InlineData("-1", "2", (int)GhostPartScaleStatus.Applied, 2f)]
        [InlineData("0.25", "-3", (int)GhostPartScaleStatus.Applied, 0.25f)]
        [InlineData("-1", "1", (int)GhostPartScaleStatus.Rejected, 1f)]
        public void ThePartSizeAndTweakScaleMultiply(string size, string tweak, int status, float factor)
        {
            ConfigNode part = Sized(size);
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", "TweakScale");
            module.AddValue("currentScaleFactor", tweak);

            GhostPartScaleResult result = GhostPartScale.Resolve(part);

            Assert.Equal((GhostPartScaleStatus)status, result.Status);
            Assert.Equal(factor, result.Factor);
            Assert.Equal(GhostPartScaleFork.Rescaled, result.Fork);
        }

        [Fact]
        public void ServoModulesAreFoundByTheirRoboticOrdinal()
        {
            var part = new ConfigNode("PART");
            part.AddNode("MODULE").AddValue("name", "ModuleLight");
            part.AddNode("MODULE").AddValue("name", "ModuleRoboticServoHinge");
            part.AddNode(Module(false, 4f, 0f, 0f));

            Assert.Equal("4", GhostVisualBuilder.FindRoboticModuleNode(
                part, 1, InfernalRoboticsServo.ServoModuleName).GetValue("commandedPosition"));
            Assert.Null(GhostVisualBuilder.FindRoboticModuleNode(part, 0, InfernalRoboticsServo.ServoModuleName));
        }
    }
}
