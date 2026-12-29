using System;
using System.Collections.Generic;
using System.Reflection;
using Parsek.Patches;
using UnityEngine;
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
#pragma warning disable xUnit1013, IDE0051, CS0414
            private void staticizeJoints() { }
            private void staticizeJoints(int other) { }
            private void destroy(Part part) { }
            private Part childPart = null, newChildPart = null, newParentPart = null;
#pragma warning restore xUnit1013, IDE0051, CS0414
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

        [Fact]
        public void TheWeldedPartsAreReadFromTheMod()
        {
            Assert.Null(DockRotateWelder.ReadPart(null, DockRotateWelder.PortField));
            Assert.Null(DockRotateWelder.ReadPart(new ChangedWelder(), DockRotateWelder.PortField));
            foreach (string field in new[] { DockRotateWelder.PortField, DockRotateWelder.HoldingField, DockRotateWelder.OnField })
            {
                var welder = new Welder();
                var part = (Part)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Part));
                typeof(Welder).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(welder, part);
                Assert.Same(part, DockRotateWelder.ReadPart(welder, field));
            }
        }

        // Ship 1 with its port 2, port 3 on it and the welded half 4, 5 behind that. Each stands 1 m
        // above the one before; the weld takes 4 and 5 down by the two ports.
        [Fact]
        public void TheWeldedHalfClosesTheGapOnTheReplay()
        {
            var tree = new Dictionary<uint, List<uint>>
            {
                { 1, new List<uint> { 2 } }, { 2, new List<uint> { 3 } },
                { 3, new List<uint> { 4 } }, { 4, new List<uint> { 5 } },
            };
            DockedEndSwitch weld = JointWeld.Closed(4, 1, 3,
                new Vector3(0, 7, 0), Quaternion.identity, new Vector3(0, 8, 0), Quaternion.identity);
            Assert.True(DockedEndSwitch.TryParse(weld.ToEvent(10), out weld));

            Dictionary<uint, List<uint>> after = GhostPlaybackLogic.RehangArm(tree, weld.ReleasedPid, weld.HoldingPid, weld.OnPid);
            Assert.Equal(new uint[] { 2, 4 }, after[1]);
            // The ports carry nothing any more, so nothing goes with them.
            Assert.Equal(new HashSet<uint> { 2 }, GhostPlaybackLogic.CollectSubtree(after, 2));
            Assert.Equal(new HashSet<uint> { 3 }, GhostPlaybackLogic.CollectSubtree(after, 3));

            var arms = new GhostDockedArms();
            GhostPlaybackLogic.SwitchLinks(arms, tree, weld);
            GhostDockedPiece half = Assert.Single(GhostPlaybackLogic.BuildDockedPieces(tree, arms.released, arms.links));
            Assert.Equal(new HashSet<uint> { 3, 4, 5 }, half.partPids);
            GhostPlaybackLogic.MoveDockedPiece(new List<GhostDockedPiece> { half }, half,
                Vector3.zero, Quaternion.identity, new Vector3(0, 3, 0), Quaternion.identity);
            Vector3 far = half.moveRot * new Vector3(0, 4, 0) + half.movePos;
            Assert.Equal(2f, far.y, 1e-4f);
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
