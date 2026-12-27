using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A seated kerbal's dismount on replay (todo SEAT-DISMOUNT-KERBAL-BLINK-2026-11-24): the
    /// parent ghost keeps the kerbal part drawn until its end when the recording ends at his EVA
    /// split (never on a crash that throws him), and his EVA ghost then spawns without the
    /// activation settle.
    /// </summary>
    [Collection("Sequential")]
    public class SeatDismountHandoffTests : IDisposable
    {
        private static uint HeldPart(IPlaybackTrajectory traj, RecordingTree tree)
        {
            GhostPlaybackLogic.ClassifyHeldDismount(traj, tree, out uint pid, out _);
            return pid;
        }

        private readonly List<string> logLines = new List<string>();
        private const uint KerbalPid = 777u;

        public SeatDismountHandoffTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static PartEvent Decoupled(double ut, string partName = "kerbalEVA", uint pid = KerbalPid)
            => new PartEvent { ut = ut, eventType = PartEventType.Decoupled, partPersistentId = pid, partName = partName };

        // SEAT-4's red run: the undock at 44.861272, the parent's end one recorded frame later.
        private static Recording SeatParent(double dismountUT = 44.861272, double endUT = 44.901272)
        {
            var rec = new Recording { RecordingId = "pod", ExplicitStartUT = 14.2, ExplicitEndUT = endUT, VesselName = "SEAT1 Seat Pod" };
            rec.PartEvents.Add(new PartEvent { ut = 20.0, eventType = PartEventType.LightOn, partPersistentId = 5u, partName = "spotLight1" });
            rec.PartEvents.Add(Decoupled(dismountUT));
            return rec;
        }

        [Theory]
        [InlineData(44.861272, "kerbalEVA", PartEventType.Decoupled, true)]       // one recorded frame
        [InlineData(44.901272, "kerbalEVAfemale", PartEventType.Decoupled, true)] // at the end
        [InlineData(44.75, "kerbalEVAVintage", PartEventType.Decoupled, true)]    // a long frame
        [InlineData(44.60, "kerbalEVA", PartEventType.Decoupled, false)]          // mid-recording
        [InlineData(44.95, "kerbalEVA", PartEventType.Decoupled, false)]          // past the end
        [InlineData(44.88, "seatExternalCmd", PartEventType.Decoupled, false)]    // not a kerbal
        [InlineData(44.88, "kerbalEVA", PartEventType.Destroyed, false)]          // not a dismount
        public void IsKerbalDismountAtRecordingEnd(double ut, string partName, PartEventType type, bool expected)
        {
            var evt = new PartEvent { ut = ut, eventType = type, partPersistentId = KerbalPid, partName = partName };
            Assert.Equal(expected, GhostPlaybackLogic.IsKerbalDismountAtRecordingEnd(evt, 44.901272));
        }

        // The parent ending on the kerbal's EVA split (the recorder's shape for a seat dismount):
        // its child branch point is an EVA with it as the one parent, and the kerbal's EVA
        // recording is a child of that split.
        private static RecordingTree EvaSplit(Recording parent, out Recording eva)
        {
            eva = Eva();
            return Tree(parent, eva, BranchPointType.EVA);
        }

        [Fact]
        public void HeldPart_IsTheKerbalDecoupledAtTheEnd_ElseNone()
        {
            Recording parent = SeatParent();
            Assert.Equal(KerbalPid, HeldPart(parent, EvaSplit(parent, out _)));
            // A dismount the recording went on past (no EVA branch there): hidden at its event.
            Recording early = SeatParent(dismountUT: 40.0);
            Assert.Equal(0u, HeldPart(early, EvaSplit(early, out _)));
            // A hatch EVA: the kerbal is no part of the vessel, nothing decouples.
            var hatch = new Recording { RecordingId = "pod", ExplicitStartUT = 0.0, ExplicitEndUT = 50.0 };
            Assert.Equal(0u, HeldPart(hatch, EvaSplit(hatch, out _)));
            Assert.Equal(0u, HeldPart(null, null));
            // A stage dropped at the end is not a kerbal.
            var stage = new Recording { RecordingId = "pod", ExplicitStartUT = 0.0, ExplicitEndUT = 50.0 };
            stage.PartEvents.Add(Decoupled(49.98, "radialDecoupler", 12u));
            Assert.Equal(0u, HeldPart(stage, EvaSplit(stage, out _)));
            // No tree to read the split from: not held.
            Assert.Equal(0u, HeldPart(SeatParent(), null));
        }

        // A vehicle with a kerbal in an external seat crashes: the joint break writes a Decoupled
        // kerbalEVA event on the parent, the parent goes on (breakup-continuous) and ends Destroyed
        // within the window, and the thrown kerbal is a child of the Breakup branch drawn from the
        // break. The parent must hide him at the event, not keep him seated beside his own ghost.
        [Fact]
        public void Crash_ThrownKerbal_IsNotHeld()
        {
            Recording parent = SeatParent(dismountUT: 44.80, endUT: 44.95);
            parent.TerminalStateValue = TerminalState.Destroyed;
            Recording thrown = Eva();
            thrown.ExplicitStartUT = 44.79;
            RecordingTree tree = Tree(parent, thrown, BranchPointType.Breakup);

            Assert.Equal(GhostPlaybackLogic.HeldDismountDestroyedTerminal,
                GhostPlaybackLogic.ClassifyHeldDismount(parent, tree, out uint pid, out string evaChild));
            Assert.Equal(0u, pid);
            Assert.Null(evaChild);
            Assert.Null(GhostPlaybackLogic.ResolveSeatDismountParent(thrown, tree));

            var state = new GhostPlaybackState { vesselName = "SEAT1 Seat Pod", recordingId = "pod" };
            GhostPlaybackLogic.BindHeldDismountKerbalPart(state, parent, tree);
            Assert.Equal(0u, state.heldDismountKerbalPartPid);
            Assert.False(GhostPlaybackLogic.IsHeldDismountEvent(state, Decoupled(44.80)));
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]") && l.Contains("Seat dismount not held")
                && l.Contains("rec=pod") && l.Contains("reason=destroyed-terminal"));
            Assert.DoesNotContain(logLines, l => l.Contains("Seat dismount at recording end"));
        }

        // Each half of the ending check refuses on its own: a Destroyed ending even under an EVA
        // split, and a Breakup / JointBreak branch even with no terminal state.
        [Fact]
        public void DestroyedEnding_IsNotHeld_EvenAtAnEvaSplit()
        {
            Recording parent = SeatParent();
            parent.TerminalStateValue = TerminalState.Destroyed;
            Assert.Equal(GhostPlaybackLogic.HeldDismountDestroyedTerminal,
                GhostPlaybackLogic.ClassifyHeldDismount(parent, EvaSplit(parent, out _), out uint pid, out _));
            Assert.Equal(0u, pid);
        }

        [Theory]
        [InlineData(BranchPointType.Breakup)]
        [InlineData(BranchPointType.JointBreak)]
        [InlineData(BranchPointType.Undock)]
        public void NonEvaSplit_IsNotHeld(BranchPointType type)
        {
            Recording parent = SeatParent();
            Recording thrown = Eva();
            RecordingTree tree = Tree(parent, thrown, type);
            Assert.Equal(GhostPlaybackLogic.HeldDismountNotEvaSplit,
                GhostPlaybackLogic.ClassifyHeldDismount(parent, tree, out uint pid, out _));
            Assert.Equal(0u, pid);
            Assert.Null(GhostPlaybackLogic.ResolveSeatDismountParent(thrown, tree));
        }

        [Fact]
        public void EvaSplit_NotEndingTheRecording_OrWithTwoParents_IsNotHeld()
        {
            // The EVA split exists, but the recording does not end at it.
            Recording parent = SeatParent();
            RecordingTree tree = EvaSplit(parent, out _);
            parent.ChildBranchPointId = null;
            Assert.Equal(GhostPlaybackLogic.HeldDismountNotEvaSplit,
                GhostPlaybackLogic.ClassifyHeldDismount(parent, tree, out _, out _));

            Recording merged = SeatParent();
            Assert.Equal(GhostPlaybackLogic.HeldDismountNotEvaSplit,
                GhostPlaybackLogic.ClassifyHeldDismount(merged, Tree(merged, Eva(), BranchPointType.EVA, 2), out _, out _));
        }

        [Fact]
        public void EvaSplit_HoldsOnlyForTheKerbalWhoLeft()
        {
            // His EVA snapshot carries the part that left the seat: held, and the child is named.
            Recording parent = SeatParent();
            RecordingTree tree = EvaSplit(parent, out Recording eva);
            eva.GhostVisualSnapshot = KerbalSnapshot(KerbalPid);
            Assert.Equal(GhostPlaybackLogic.HeldDismountHeld,
                GhostPlaybackLogic.ClassifyHeldDismount(parent, tree, out uint pid, out string evaChild));
            Assert.Equal(KerbalPid, pid);
            Assert.Equal("jeb", evaChild);
            Assert.Same(parent, GhostPlaybackLogic.ResolveSeatDismountParent(eva, tree));

            // The EVA child is another kerbal (another part): not this dismount.
            eva.GhostVisualSnapshot = KerbalSnapshot(778u);
            Assert.Equal(GhostPlaybackLogic.HeldDismountNoEvaChild,
                GhostPlaybackLogic.ClassifyHeldDismount(parent, tree, out pid, out _));
            Assert.Equal(0u, pid);
            Assert.Null(GhostPlaybackLogic.ResolveSeatDismountParent(eva, tree));

            // The split's only child is a vessel, no EVA kerbal.
            eva.GhostVisualSnapshot = null;
            eva.EvaCrewName = null;
            Assert.Equal(GhostPlaybackLogic.HeldDismountNoEvaChild,
                GhostPlaybackLogic.ClassifyHeldDismount(parent, tree, out _, out _));
        }

        private static ConfigNode KerbalSnapshot(uint partPid)
        {
            var vessel = new ConfigNode("VESSEL");
            ConfigNode part = vessel.AddNode("PART");
            part.AddValue("name", "kerbalEVA");
            part.AddValue("persistentId", partPid.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return vessel;
        }

        [Fact]
        public void Bind_HoldsOnlyThatPartsDecoupled_AndLogs()
        {
            var state = new GhostPlaybackState { vesselName = "SEAT1 Seat Pod", recordingId = "pod" };
            Recording parent = SeatParent();
            GhostPlaybackLogic.BindHeldDismountKerbalPart(state, parent, EvaSplit(parent, out _));
            Assert.Equal(KerbalPid, state.heldDismountKerbalPartPid);
            Assert.Equal("jeb", state.heldDismountEvaRecordingId);
            Assert.True(GhostPlaybackLogic.IsHeldDismountEvent(state, Decoupled(44.86)));
            Assert.False(GhostPlaybackLogic.IsHeldDismountEvent(state, Decoupled(44.86, "kerbalEVA", 778u)));
            Assert.False(GhostPlaybackLogic.IsHeldDismountEvent(state,
                new PartEvent { ut = 44.86, eventType = PartEventType.Destroyed, partPersistentId = KerbalPid, partName = "kerbalEVA" }));
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]") && l.Contains("Seat dismount at recording end")
                && l.Contains("kerbalPartPid=777") && l.Contains("evaRec=jeb") && l.Contains("endUT=44.901"));

            Recording early = SeatParent(dismountUT: 40.0);
            GhostPlaybackLogic.BindHeldDismountKerbalPart(state, early, EvaSplit(early, out _));
            Assert.Equal(0u, state.heldDismountKerbalPartPid);
            Assert.Null(state.heldDismountEvaRecordingId);
            Assert.False(GhostPlaybackLogic.IsHeldDismountEvent(state, Decoupled(40.0)));
        }

        [Fact]
        public void HeldDecoupled_IsTalliedAsHeld_AndTouchesNoGhost()
        {
            var state = new GhostPlaybackState { heldDismountKerbalPartPid = KerbalPid };
            var tally = new GhostPartEventApplyTally();
            bool visibilityChanged = false, reentry = false, audio = false;
            HashSet<uint> placed = null;
            GhostPlaybackLogic.ApplyOnePartEvent(tally, state, null, null, null, Decoupled(44.86), 44.87,
                true, ref visibilityChanged, ref reentry, ref audio, ref placed);
            Assert.False(visibilityChanged);
            Assert.False(reentry);
            List<string> lines = tally.RenderLines(3);
            Assert.Single(lines);
            Assert.Contains("family=Decoupled surface=visibility rec=3 pid=777 applied=0 skipped=1 reason=held-until-ghost-end", lines[0]);
        }

        [Fact]
        public void Release_WithNoGhostOrNoHeldPart_DoesNothing()
        {
            GhostPlaybackLogic.ReleaseHeldDismountKerbalPart(null, 0);
            GhostPlaybackLogic.ReleaseHeldDismountKerbalPart(new GhostPlaybackState { heldDismountKerbalPartPid = KerbalPid }, 0);
            GhostPlaybackLogic.ReleaseHeldDismountKerbalPart(new GhostPlaybackState(), 0);
            Assert.DoesNotContain(logLines, l => l.Contains("Seat dismount kerbal part hidden"));
        }

        // ---- the pod's ghost drawn on past its end (SeamCarry) until his own ghost and the pod's next one are ----

        // Rows: the pod, its next piece, the kerbal on EVA; the first ends at the seam of the other two.
        private static TrajectoryPlaybackFlags[] SeamFlags(string evaRowId = "jeb")
        {
            var flags = new TrajectoryPlaybackFlags[3];
            flags[0].recordingId = "pod";
            flags[0].seamSuccessors = new[] { 1, 2 };
            flags[1].recordingId = "podAfter";
            flags[2].recordingId = evaRowId;
            return flags;
        }

        // catches: SEAT-4 2026-12-27_0608, the kerbal in his seat and beside it while the pod's next ghost settled.
        [Fact]
        public void SeatedKerbal_IsTakenOverByHisOwnGhostAlone_NotByThePodsNextOne()
        {
            Assert.True(SeamCarry.IsSeatedKerbalTakenOver(SeamFlags(), 0, "jeb", row => row == 2));
            // His ghost is not up yet (still building, or never built): he stays in the seat.
            Assert.False(SeamCarry.IsSeatedKerbalTakenOver(SeamFlags(), 0, "jeb", row => row == 1));
            Assert.False(SeamCarry.IsSeatedKerbalTakenOver(SeamFlags(), 0, "jeb", row => false));
            // A further ship of a loop: its rows carry the recordings' ids with the ship's mark.
            Assert.True(SeamCarry.IsSeatedKerbalTakenOver(SeamFlags(ShipRowId.Of("jeb", 1)), 0, "jeb", row => row == 2));
        }

        [Fact]
        public void SeatedKerbal_NoTakeOver_WhereNoneIsHeld_OrHisRowIsNotPlayed()
        {
            Assert.False(SeamCarry.IsSeatedKerbalTakenOver(SeamFlags(), 0, null, row => true));
            Assert.False(SeamCarry.IsSeatedKerbalTakenOver(SeamFlags(), 0, "bob", row => true));
            Assert.False(SeamCarry.IsSeatedKerbalTakenOver(SeamFlags(), 1, "jeb", row => true));
            Assert.False(SeamCarry.IsSeatedKerbalTakenOver(SeamFlags(), 3, "jeb", row => true));
            Assert.False(SeamCarry.IsSeatedKerbalTakenOver(null, 0, "jeb", row => true));
            TrajectoryPlaybackFlags[] skipped = SeamFlags();
            skipped[2].skipGhost = true;
            Assert.False(SeamCarry.IsSeatedKerbalTakenOver(skipped, 0, "jeb", row => true));
            // His row past the list the flags were made for.
            TrajectoryPlaybackFlags[] shorter = SeamFlags();
            Array.Resize(ref shorter, 2);
            Assert.False(SeamCarry.IsSeatedKerbalTakenOver(shorter, 0, "jeb", row => true));
        }

        // The ghosts are GameObjects, so the step itself is read from the source: it runs after every row had its
        // turn, and before the tests that keep a watched pod's ghost and wait for the pod's next one.
        [Fact]
        public void Engine_LetsTheSeatedKerbalGo_BeforeItWaitsForTheOtherSuccessors()
        {
            string ghost = System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost");
            string code = SourceScanText.ReadCode(System.IO.Path.Combine(ghost, "GhostPlaybackEngine.SeamCarry.cs"));
            string step = code.Substring(code.IndexOf("private void HideCarriedGhostsTakenOver(", StringComparison.Ordinal));
            int asked = step.IndexOf("SeamCarry.IsSeatedKerbalTakenOver(", StringComparison.Ordinal);
            int release = step.IndexOf("GhostPlaybackLogic.ReleaseHeldDismountKerbalPart(", StringComparison.Ordinal);
            int watched = step.IndexOf("IsGhostHeld(i)", StringComparison.Ordinal);
            int allDrawn = step.IndexOf("AreSeamSuccessorsDrawn(", StringComparison.Ordinal);
            Assert.True(asked >= 0 && asked < release && release < watched && watched < allDrawn,
                $"asked={asked} release={release} watched={watched} allDrawn={allDrawn}");
        }

        private static RecordingTree Tree(Recording parent, Recording child, BranchPointType type, int parents = 1)
        {
            var tree = new RecordingTree { Id = "tree" };
            var bp = new BranchPoint { Id = "bp", UT = parent.EndUT, Type = type };
            for (int i = 0; i < parents; i++) bp.ParentRecordingIds.Add(i == 0 ? parent.RecordingId : "other");
            bp.ChildRecordingIds.Add(child.RecordingId);
            parent.ChildBranchPointId = bp.Id;
            tree.BranchPoints.Add(bp);
            tree.Recordings[parent.RecordingId] = parent;
            tree.Recordings[child.RecordingId] = child;
            child.ParentBranchPointId = "bp";
            child.TreeId = parent.TreeId = "tree";
            return tree;
        }

        private static Recording Eva()
            => new Recording { RecordingId = "jeb", EvaCrewName = "Jebediah Kerman", VesselName = "Jebediah Kerman",
                ExplicitStartUT = 44.901272, ExplicitEndUT = 55.0 };

        [Fact]
        public void SeatDismountParent_IsTheEvaBranchParentEndingOnTheDismount()
        {
            Recording parent = SeatParent();
            Recording eva = Eva();
            Assert.Same(parent, GhostPlaybackLogic.ResolveSeatDismountParent(eva, Tree(parent, eva, BranchPointType.EVA)));

            // A hatch EVA: the parent decouples no kerbal, his EVA ghost keeps the settle.
            Recording hatchParent = new Recording { RecordingId = "pod", ExplicitStartUT = 0.0, ExplicitEndUT = 44.9 };
            Recording hatchEva = Eva();
            Assert.Null(GhostPlaybackLogic.ResolveSeatDismountParent(hatchEva, Tree(hatchParent, hatchEva, BranchPointType.EVA)));

            // Not an EVA branch, two parents, not an EVA kerbal, no tree.
            Recording undockChild = Eva();
            Assert.Null(GhostPlaybackLogic.ResolveSeatDismountParent(undockChild, Tree(SeatParent(), undockChild, BranchPointType.Undock)));
            Recording twoParents = Eva();
            Assert.Null(GhostPlaybackLogic.ResolveSeatDismountParent(twoParents, Tree(SeatParent(), twoParents, BranchPointType.EVA, 2)));
            Recording vessel = Eva();
            RecordingTree t = Tree(SeatParent(), vessel, BranchPointType.EVA);
            vessel.EvaCrewName = null;
            Assert.Null(GhostPlaybackLogic.ResolveSeatDismountParent(vessel, t));
            Assert.Null(GhostPlaybackLogic.ResolveSeatDismountParent(Eva(), null));
        }

        [Theory]
        [InlineData(44.901272, 44.901272, true)]
        [InlineData(44.901272, 44.921272, true)]   // his first sample one physics step later
        [InlineData(44.901272, 45.2, false)]       // not right after the parent's end
        [InlineData(44.95, 44.90, false)]          // before the parent's end
        public void Handoff_IsTheFirstSampleRightAfterTheParentsEnd(double parentEndUT, double seamUT, bool expected)
            => Assert.Equal(expected, GhostPlaybackLogic.IsSeatDismountHandoff(parentEndUT, seamUT));

        [Theory]
        [InlineData(44.90, 44.92, false)]   // before his first sample
        [InlineData(44.92, 44.92, true)]
        [InlineData(45.50, 44.92, true)]
        [InlineData(46.00, 44.92, false)]   // a late first spawn (warp, time jump) keeps the settle
        public void SpawnWindow_StartsAtHisFirstSample(double currentUT, double seamUT, bool expected)
            => Assert.Equal(expected, GhostPlaybackLogic.IsWithinSeatDismountSpawnWindow(currentUT, seamUT));
    }
}
