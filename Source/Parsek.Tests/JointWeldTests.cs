using System;
using System.Collections.Generic;
using System.Reflection;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Two ships welded at their docking ports by the mod Dock Rotate (<see cref="JointWeld"/>): the
    /// joints it builds again are no separation, and its two ports go without an explosion.
    /// </summary>
    [Collection("Sequential")]
    public class JointWeldTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public JointWeldTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            JointWeld.EndHangAgain();
            JointWeld.EndRemovePort();
            ParsekLog.ResetTestOverrides();
        }

        // The mod's class as read from 1.12.1.57 (JointWelder.cs), and one that lost its methods.
        private class Welder
        {
#pragma warning disable xUnit1013, IDE0051
            private void staticizeJoints() { }
            private void staticizeJoints(int other) { }
            private void destroy(Part part) { }
#pragma warning restore xUnit1013, IDE0051
        }

        private class ChangedWelder { }

        [Fact]
        public void OnlyThePortBeingRemovedGoesWithoutAnExplosion()
        {
            Assert.Equal(PartEventType.Destroyed, JointWeld.DeathEvent(7, PartEventType.Destroyed));
            // A part whose id was never read is not the port "0" of a closed scope.
            Assert.Equal(PartEventType.Destroyed, JointWeld.DeathEvent(0, PartEventType.Destroyed));
            JointWeld.BeginRemovePort(7);
            Assert.Equal(PartEventType.InventoryPartRemoved, JointWeld.DeathEvent(7, PartEventType.Destroyed));
            Assert.Equal(PartEventType.ParachuteDestroyed, JointWeld.DeathEvent(8, PartEventType.ParachuteDestroyed));
            JointWeld.EndRemovePort();
            Assert.Equal(PartEventType.Destroyed, JointWeld.DeathEvent(7, PartEventType.Destroyed));
        }

        [Fact]
        public void BothStepsAreFoundByNameAndArguments()
        {
            MethodBase joints = DockRotateWelder.Resolve(typeof(Welder), DockRotateWelder.JointsMethod);
            Assert.Empty(joints.GetParameters());
            MethodBase port = DockRotateWelder.Resolve(typeof(Welder), DockRotateWelder.PortMethod);
            Assert.Equal(typeof(Part), Assert.Single(port.GetParameters()).ParameterType);
            Assert.Null(DockRotateWelder.Resolve(typeof(ChangedWelder), DockRotateWelder.PortMethod));
            Assert.Null(DockRotateWelder.Resolve(null, DockRotateWelder.JointsMethod));
        }

        [Theory]
        [InlineData(typeof(DockRotateWeldJointsPatch))]
        [InlineData(typeof(DockRotateWeldPortPatch))]
        public void WithoutTheModThePatchIsSkippedInSilence(Type patch)
        {
            MethodInfo prepare = patch.GetMethod("Prepare", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.Equal(false, prepare.Invoke(null, null));
            Assert.Empty(logLines);
        }

        // Each recorder's joint break handler asks before it writes the event that hides the parts.
        [Theory]
        [InlineData("FlightRecorder.PartEvents.cs", "private void OnPartJointBreak(PartJoint joint, float breakForce)",
            "MarkJointChildDecoupled(")]
        [InlineData("BackgroundRecorder.GameEventHandlers.cs",
            "internal void OnBackgroundPartJointBreak(PartJoint joint, float breakForce)", "BuildDecoupledPartEvent(")]
        public void AJointBuiltAgainIsNoSeparation(string file, string method, string writes)
        {
            string body = FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("Recording", file)), method);
            int asks = body.IndexOf("if (JointWeld.HangsAgain)", StringComparison.Ordinal);
            int write = body.IndexOf(writes, StringComparison.Ordinal);
            Assert.True(asks >= 0 && write > asks, $"asks={asks} writes={write}");
        }
    }
}
