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
    /// joints it builds again are no separation, and its two ports go without an explosion. And by
    /// Konstruction and Kaboom!, which also move the welded half up.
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
            JointWeld.EndWeld();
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

        // Konstruction as read from 112.0.1 (ModuleWeldablePort.cs, WeldingData.cs), and changed ones.
        private class WeldData
        {
            public Part DockingPortA { get; set; }
            public Part DockingPortB { get; set; }
            public Part LinkedPartA { get; set; }
            public Part LinkedPartB { get; set; }
        }

        // Kaboom! as read from 1.4.2.0 (Welding.cs, WeldingData.cs).
        private class GlueData : WeldData { public Part KaboomGluedPart { get; set; } }

        private class WeldDataWithoutPorts { public Part LinkedPartB { get; set; } }

#pragma warning disable xUnit1013, IDE0051, IDE0060
        private class WeldablePort
        {
            private void PerformWeld(WeldData wData, bool compress, bool fixRotation = false) { }
        }

        private class Gluer { private bool PerformWeld(GlueData wData, bool compress) => true; }

        private class WeldablePortWithOtherData { private void PerformWeld(WeldDataWithoutPorts wData) { } }

        private class WeldablePortWithoutData { private void PerformWeld() { } }
#pragma warning restore xUnit1013, IDE0051, IDE0060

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
        [InlineData(typeof(KonstructionWeldPatch))]
        [InlineData(typeof(KaboomWeldPatch))]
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

        [Fact]
        public void KonstructionsWeldIsFoundWithItsTwoParts()
        {
            MethodBase weld = KonstructionWeldPatch.Resolve(typeof(WeldablePort),
                out PropertyInfo moved, out PropertyInfo port);
            Assert.Equal("PerformWeld", weld.Name);
            Assert.Equal(("LinkedPartB", "DockingPortB"), (moved.Name, port.Name));
            foreach (Type changed in new[] { typeof(WeldablePortWithOtherData), typeof(WeldablePortWithoutData),
                typeof(ChangedWelder), null })
                Assert.Null(KonstructionWeldPatch.Resolve(changed, out _, out _));
        }

        [Fact]
        public void KaboomsGlueIsFoundWithThePartItTakesOut()
        {
            MethodBase glue = KaboomWeldPatch.Resolve(typeof(Gluer),
                out PropertyInfo moved, out PropertyInfo port, out PropertyInfo glued);
            Assert.Equal("PerformWeld", glue.Name);
            Assert.Equal(("LinkedPartB", "DockingPortB", "KaboomGluedPart"), (moved.Name, port.Name, glued.Name));
            foreach (Type changed in new[] { typeof(WeldablePort), typeof(WeldablePortWithoutData), null })
                Assert.Null(KaboomWeldPatch.Resolve(changed, out _, out _, out _));
        }

        // Glue takes two parts out before the same part, one after the other: it goes on from where the
        // first left it, also when the recorder's own list was saved and emptied in between.
        [Fact]
        public void ASecondWeldGoesOnFromWhereTheFirstEnded()
        {
            var saved = new List<PartEvent>();
            Assert.Equal(0f, JointWeld.MovedSoFar(9, null, saved));
            JointWeld.AddSlide(saved, 9, "fuelTank", 0f, 0.5f, 40.0);
            Assert.Equal(0f, JointWeld.MovedSoFar(8, saved, null));
            var events = new List<PartEvent>();
            float before = JointWeld.MovedSoFar(9, saved, events);
            JointWeld.AddSlide(events, 9, "fuelTank", before, 0.25f, 50.0);
            Assert.Equal(new[] { 0.5f, 0.75f }, events.ConvertAll(e => e.value));
            Assert.Equal(0.75f, JointWeld.MovedSoFar(9, saved, events));
        }

        [Fact]
        public void TheWeldedHalfMovesUpAtOnce()
        {
            var events = new List<PartEvent>();
            JointWeld.AddSlide(events, 9, "fuelTank", 0f, 0.56f, 40.0);
            Assert.Collection(events,
                e => Assert.Equal((PartEventType.RoboticMotionStarted, 0f), (e.eventType, e.value)),
                e => Assert.Equal((PartEventType.RoboticMotionStopped, 0.56f), (e.eventType, e.value)));
            Assert.All(events, e => Assert.Equal((40.0, 9u, "fuelTank", JointTurn.WeldSlideIndex),
                (e.ut, e.partPersistentId, e.partName, e.moduleIndex)));
            Assert.Contains(logLines, l => l.Contains("[" + JointWeld.Tag + "]") && l.Contains("moved up by 0.560 m"));

            // "Weld", unlike "Compress", leaves the half where it was.
            events.Clear();
            JointWeld.AddSlide(events, 9, "fuelTank", 0f, 0.001f, 41.0);
            Assert.Empty(events);
            Assert.Contains(logLines, l => l.Contains("0.001 m, not recorded"));
        }

        // The half has moved by then, and the replay moves it before the ports blow.
        [Theory]
        [InlineData("FlightRecorder.PartEvents.cs", "private void OnPartDie(Part p)")]
        [InlineData("BackgroundRecorder.GameEventHandlers.cs", "internal void OnBackgroundPartDie(Part p)")]
        public void ThePortsEndWritesTheMoveFirst(string file, string method)
        {
            string body = FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("Recording", file)), method);
            int slide = body.IndexOf("JointWeld.RecordSlide(p, ", StringComparison.Ordinal);
            int death = body.IndexOf("BuildDestroyedPartEvent(", StringComparison.Ordinal);
            Assert.True(slide >= 0 && death > slide, $"slide={slide} death={death}");
        }

        // Each recorder's joint break handler asks before it writes the event that hides the parts.
        [Theory]
        [InlineData("FlightRecorder.PartEvents.cs", "internal void OnPartJointBreak(PartJoint joint, float breakForce)",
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
