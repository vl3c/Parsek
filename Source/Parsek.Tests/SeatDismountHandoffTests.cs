using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A seated kerbal's dismount on replay (todo SEAT-DISMOUNT-KERBAL-BLINK-2026-11-24): the
    /// parent ghost keeps the kerbal part drawn until its end when the recording ends on the
    /// dismount, and his EVA ghost then spawns without the activation settle.
    /// </summary>
    [Collection("Sequential")]
    public class SeatDismountHandoffTests : IDisposable
    {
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

        [Fact]
        public void HeldPart_IsTheKerbalDecoupledAtTheEnd_ElseNone()
        {
            Assert.Equal(KerbalPid, GhostPlaybackLogic.ResolveHeldDismountKerbalPart(SeatParent()));
            // A dismount the recording went on past (no EVA branch there): hidden at its event.
            Assert.Equal(0u, GhostPlaybackLogic.ResolveHeldDismountKerbalPart(SeatParent(dismountUT: 40.0)));
            // A hatch EVA: the kerbal is no part of the vessel, nothing decouples.
            var hatch = new Recording { ExplicitStartUT = 0.0, ExplicitEndUT = 50.0 };
            Assert.Equal(0u, GhostPlaybackLogic.ResolveHeldDismountKerbalPart(hatch));
            Assert.Equal(0u, GhostPlaybackLogic.ResolveHeldDismountKerbalPart(null));
            // A stage dropped at the end is not a kerbal.
            var stage = new Recording { ExplicitStartUT = 0.0, ExplicitEndUT = 50.0 };
            stage.PartEvents.Add(Decoupled(49.98, "radialDecoupler", 12u));
            Assert.Equal(0u, GhostPlaybackLogic.ResolveHeldDismountKerbalPart(stage));
        }

        [Fact]
        public void Bind_HoldsOnlyThatPartsDecoupled_AndLogs()
        {
            var state = new GhostPlaybackState { vesselName = "SEAT1 Seat Pod", recordingId = "pod" };
            GhostPlaybackLogic.BindHeldDismountKerbalPart(state, SeatParent());
            Assert.Equal(KerbalPid, state.heldDismountKerbalPartPid);
            Assert.True(GhostPlaybackLogic.IsHeldDismountEvent(state, Decoupled(44.86)));
            Assert.False(GhostPlaybackLogic.IsHeldDismountEvent(state, Decoupled(44.86, "kerbalEVA", 778u)));
            Assert.False(GhostPlaybackLogic.IsHeldDismountEvent(state,
                new PartEvent { ut = 44.86, eventType = PartEventType.Destroyed, partPersistentId = KerbalPid, partName = "kerbalEVA" }));
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]") && l.Contains("Seat dismount at recording end")
                && l.Contains("kerbalPartPid=777") && l.Contains("endUT=44.901"));

            GhostPlaybackLogic.BindHeldDismountKerbalPart(state, SeatParent(dismountUT: 40.0));
            Assert.Equal(0u, state.heldDismountKerbalPartPid);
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

        private static RecordingTree Tree(Recording parent, Recording child, BranchPointType type, int parents = 1)
        {
            var tree = new RecordingTree { Id = "tree" };
            var bp = new BranchPoint { Id = "bp", UT = parent.EndUT, Type = type };
            for (int i = 0; i < parents; i++) bp.ParentRecordingIds.Add(i == 0 ? parent.RecordingId : "other");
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
