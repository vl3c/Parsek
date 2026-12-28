using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Konstruction's moving arms (ModuleServo, 112.0.1): the number Parsek records is how far the
    /// first transform has gone, live and from a save alike, and the others stand in the ratio of the
    /// steps in the part's config.
    /// </summary>
    public class KonstructionServoTests
    {
        // PAL_Crane (two transforms, opposite ways) and PAL_Claw (a slide).
        private const string Mast = "MastPivot,-90,0,0,70,0,0,0.01,0,0,Mast,-90,0,0,70,0,0,-0.01,0,0";
        private const string Claw = "Claw01,0,-0.6,0,0,.1,0,0,0.0001,0,Claw02,0,0.6,0,0,-.1,0,0,-0.0001,0";
        private const string MastDeltas = "MastPivot,-35.500000,0.000000,0.000000,Mast,35.500000,0.000000,0.000000";

        private static FakeModuleFieldValues Live(string config, string mode, string deltas)
        {
            var fields = new FakeModuleFieldValues();
            if (config != null) fields.WithString(KonstructionServo.ConfigField, config);
            if (mode != null) fields.WithString(KonstructionServo.ModeField, mode);
            if (deltas != null) fields.WithString(KonstructionServo.DeltasField, deltas);
            return fields;
        }

        private static bool Record(FakeModuleFieldValues fields, out float value, out float band, out string source)
            => FlightRecorder.TryClassifyRoboticPositionFromFieldValues(
                fields, KonstructionServo.ServoModuleName, out value, out band, out source);

        [Theory]
        [InlineData(null, 0.5f)]
        [InlineData("rotate", 0.5f)]
        [InlineData("translate", 0.01f)]
        public void TheRecorderReadsHowFarTheFirstTransformHasGone(string mode, float deadband)
        {
            Assert.True(Record(Live(Mast, mode, MastDeltas), out float value, out float band, out string source));

            Assert.Equal(-35.5f, value, 0.001f);
            Assert.Equal(deadband, band);
            Assert.Equal(KonstructionServo.DeltasField, source);
        }

        [Theory]
        [InlineData("Boom,0.000000,0.000000,-1.234567", -1.234567f)]
        [InlineData("Leg01,0.000000,-0.810000,0.000000,Leg02,0.000000,-0.810000,0.000000", -0.81f)]
        [InlineData("MountBase, 179.999999,0,0", 180f)]
        public void EveryAxisIsRead(string deltas, float way)
        {
            Assert.True(KonstructionServo.TryReadDeltas(deltas, out float value));
            Assert.Equal(way, value, 1e-5f);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void AServoThatNeverMovedStandsAtRest(string deltas)
        {
            Assert.True(Record(Live(Mast, null, deltas), out float value, out _, out _));
            Assert.Equal(0f, value);
        }

        [Theory]
        [InlineData(null, MastDeltas)]
        [InlineData(Mast, "MastPivot,1,2")]
        [InlineData(Mast, "MastPivot,one,0,0")]
        [InlineData(Mast, "MastPivot,NaN,0,0")]
        public void WhatIsNotReadableIsNotRecorded(string config, string deltas)
        {
            Assert.False(Record(Live(config, null, deltas), out _, out _, out string source));
            Assert.Null(source);
        }

        [Fact]
        public void TheOtherTransformsStandInTheRatioOfTheSteps()
        {
            List<KonstructionServoMove> mast = KonstructionServo.ParseConfig(Mast);
            List<KonstructionServoMove> claw = KonstructionServo.ParseConfig(Claw);

            Assert.Equal(new[] { "MastPivot", "Mast" }, new[] { mast[0].transform, mast[1].transform });
            Assert.Equal(new Vector3(1f, 0f, 0f), mast[0].perUnit);
            Assert.Equal(new Vector3(-1f, 0f, 0f), mast[1].perUnit);
            Assert.Equal(new Vector3(0f, 1f, 0f), claw[0].perUnit);
            Assert.Equal(new Vector3(0f, -1f, 0f), claw[1].perUnit);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("Boom,0,0,-2")]
        [InlineData("Boom,0,0,-2,0,0,2,0,0,0")]
        [InlineData("Boom,0,0,-2,0,0,2,0,0,fast")]
        public void AConfigThatMovesNothingGivesNoTransforms(string config)
            => Assert.Null(KonstructionServo.ParseConfig(config));

        [Fact]
        public void TheSnapshotPoseIsTheNumberTheRecorderReads()
        {
            var module = new ConfigNode("MODULE");
            module.AddValue("name", KonstructionServo.ServoModuleName);
            Assert.False(PartStateSeeder.TryParseSnapshotRoboticPose(
                module, KonstructionServo.ServoModuleName, "PAL_Crane", "1", 0, out _));

            module.AddValue(KonstructionServo.DeltasField, MastDeltas);
            Assert.True(PartStateSeeder.TryParseSnapshotRoboticPose(
                module, KonstructionServo.ServoModuleName, "PAL_Crane", "1", 0, out float pose));
            Assert.Equal(-35.5f, pose, 0.001f);
        }

        [Fact]
        public void TheModuleTakesARoboticNumber()
        {
            Assert.True(FlightRecorder.IsRoboticModuleName("ModuleServo"));
            Assert.False(FlightRecorder.IsRoboticModuleName("ModuleServoController"));
        }
    }
}
