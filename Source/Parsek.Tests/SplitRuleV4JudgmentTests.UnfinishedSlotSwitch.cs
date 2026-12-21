using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// UNFINISHED-SLOT-CLOSED-BY-LATER-SWITCH-COMMIT: a probe separated with a Rewind Point is
    /// committed as an open Unfinished Flight (CommittedProvisional), then flown on by Switch-To /
    /// Fly in a LATER commit. The slot's tip follows the vessel through the switch continuation,
    /// so the new tip must inherit the slot's open state, or the reaper deletes the rewind point
    /// (Steam save 46: three probes lost their rewind points this way). A closed slot must stay
    /// closed, and an ending that concludes the slot (a recovery) closes it.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        private const string UsTree = "t-uslot";
        private const string UsDecoupleBp = "bp-us-decouple";
        private const string UsRpId = "rp_us";
        private const uint UsCarrierPid = 610u, UsProbePid = 620u, UsLaunchPid = 600u;
        private const string UsCarrierGuid = "61a7e1102b3c4d5e8f90a1b2c3d4e5f6";
        private const string UsProbeGuid = "62a7e1102b3c4d5e8f90a1b2c3d4e5f6";
        private const string UsLaunchGuid = "60a7e1102b3c4d5e8f90a1b2c3d4e5f6";

        /// <summary>The launch row splits at <see cref="UsDecoupleBp"/> into the carrier (the
        /// focus slot) and the probe; the Rewind Point names both slots. Committed through the
        /// real CommitTree and the real optimizer pass.</summary>
        private RewindPoint UsCommitSeparatedProbe()
            => UsCommitSeparatedProbe(TerminalState.Orbiting, SplitRuleV4.Version, chainedProbe: false);

        private RewindPoint UsCommitSeparatedProbe(TerminalState probeEnding, int splitRuleVersion, bool chainedProbe)
            => UsCommitSeparatedProbe(probeEnding, splitRuleVersion, chainedProbe, secondOpenProbe: false);

        /// <param name="probeEnding">The probe's ending at the first commit (Landed leaves its
        /// slot closed, Orbiting opens it).</param>
        /// <param name="splitRuleVersion">The split rule version the build commits under: 4
        /// keeps the committed instance on a later commit, 3 and below replace it with the live
        /// copy (the strict replace path).</param>
        /// <param name="chainedProbe">The probe's flight as two chain pieces (us-probe,
        /// whatever id the version-4 pass gives the second), the save-46 shape of a slot head
        /// an optimizer split at its circularization.</param>
        /// <param name="secondOpenProbe">A second probe (slot 2) left open, so sealing the
        /// first probe's slot does not reap the point.</param>
        private RewindPoint UsCommitSeparatedProbe(TerminalState probeEnding, int splitRuleVersion, bool chainedProbe,
            bool secondOpenProbe)
        {
            Recording launch = SwRow("us-launch", UsLaunchPid, UsLaunchGuid, 0, 400);
            launch.ChildBranchPointId = UsDecoupleBp;
            launch.TerminalStateValue = null;
            Recording carrier = SwRow("us-carrier", UsCarrierPid, UsCarrierGuid, 400, 600);
            carrier.ParentBranchPointId = UsDecoupleBp;
            Recording probe = SwRow("us-probe", UsProbePid, UsProbeGuid, 400, 600);
            if (chainedProbe)
            {
                probe = Build("us-probe", 400, Suborbital(100), Burn(60), Coast(300));
                probe.VesselPersistentId = UsProbePid;
                probe.RecordedVesselGuid = UsProbeGuid;
                Orbiting(probe, 680000, 0.006);
                probe.VesselSnapshot = SwSnapshot(UsProbePid);
                probe.GhostVisualSnapshot = SwSnapshot(UsProbePid);
            }
            probe.ParentBranchPointId = UsDecoupleBp;
            probe.TerminalStateValue = probeEnding;
            RecordingTree tree = SwTree(UsTree, "us-launch", launch, carrier, probe);
            var bpChildren = new List<string> { "us-carrier", "us-probe" };
            if (secondOpenProbe)
            {
                Recording probe2 = SwRow("us-probe2", UsProbePid + 1, "63a7e1102b3c4d5e8f90a1b2c3d4e5f6", 400, 600);
                probe2.ParentBranchPointId = UsDecoupleBp;
                tree.AddOrReplaceRecording(probe2);
                bpChildren.Add("us-probe2");
            }
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = UsDecoupleBp,
                UT = 400,
                Type = BranchPointType.JointBreak,
                RewindPointId = UsRpId,
                ParentRecordingIds = new List<string> { "us-launch" },
                ChildRecordingIds = bpChildren,
            });

            var rp = new RewindPoint
            {
                RewindPointId = UsRpId,
                BranchPointId = UsDecoupleBp,
                UT = 400,
                SessionProvisional = false,
                FocusSlotIndex = 0,
                ChildSlots = new List<ChildSlot>
                {
                    new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "us-carrier", Controllable = true },
                    new ChildSlot { SlotIndex = 1, OriginChildRecordingId = "us-probe", Controllable = true },
                },
            };
            if (secondOpenProbe)
                rp.ChildSlots.Add(new ChildSlot { SlotIndex = 2, OriginChildRecordingId = "us-probe2", Controllable = true });
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint> { rp },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();

            if (splitRuleVersion == SplitRuleV4.Version)
            {
                CommitThroughTheRealPath(tree);
            }
            else
            {
                SplitRuleV4.CurrentVersionForTesting = splitRuleVersion;
                foreach (Recording r in tree.Recordings.Values)
                {
                    r.TreeId = tree.Id;
                    r.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
                }
                Assert.True(TreeCommitService.CommitTree(tree));
                Assert.All(Stored(tree.Id).Recordings.Values, r => Assert.Equal(splitRuleVersion, r.SplitRuleVersion));
            }
            CommittedListOptimizer.RunOptimizationPass();
            MergeState expected = probeEnding == TerminalState.Landed
                ? MergeState.Immutable : MergeState.CommittedProvisional;
            Assert.Equal(expected, Stored(UsTree).Recordings["us-probe"].MergeState);
            if (chainedProbe)
            {
                Recording piece = UsProbeChainTip();
                Assert.NotEqual("us-probe", piece.RecordingId);
                Assert.Equal(expected, piece.MergeState);
            }
            if (secondOpenProbe)
                Assert.Equal(MergeState.CommittedProvisional, Stored(UsTree).Recordings["us-probe2"].MergeState);
            Assert.Equal(MergeState.Immutable, Stored(UsTree).Recordings["us-carrier"].MergeState);
            Assert.Equal(probeEnding == TerminalState.Landed && !secondOpenProbe,
                RewindPointReaper.IsReapEligible(rp, NoSupersedes));
            return rp;
        }

        /// <summary>The last chain piece of the probe's own chain.</summary>
        private static Recording UsProbeChainTip()
        {
            Recording head = Stored(UsTree).Recordings["us-probe"];
            Assert.False(string.IsNullOrEmpty(head.ChainId), "the version-4 pass cut the probe into a chain");
            return Stored(UsTree).Recordings.Values
                .Where(r => r.ChainId == head.ChainId)
                .OrderBy(r => r.ChainIndex).Last();
        }

        private static readonly List<RecordingSupersedeRelation> NoSupersedes =
            new List<RecordingSupersedeRelation>();

        /// <summary><see cref="SwFlyOnAndCommit"/> with a hook run on the committed rows while
        /// the live copy is being flown (a Seal or a Stash pressed during the flight).</summary>
        private static void UsFlyOnAndCommit(string parentId, string segmentId, string bpId,
            double switchUT, TerminalState ending, Action duringFlight)
        {
            RecordingTree live = LiveCopy(Stored(UsTree));
            Recording parent = Stored(UsTree).Recordings[parentId];
            foreach (Recording r in live.Recordings.Values)
            {
                Recording c = Stored(UsTree).Recordings[r.RecordingId];
                r.VesselSnapshot = c.VesselSnapshot;
                r.GhostVisualSnapshot = c.GhostVisualSnapshot;
            }
            var created = SwitchSegmentBuilder.CreateSwitchContinuationSegment(live, parentId, parent.VesselPersistentId,
                parent.VesselName, switchUT, SwitchSegmentEntryReason.TrackingStationFly, Guid.NewGuid(), Guid.NewGuid(),
                segmentId, bpId, ut => new TrajectoryPoint { ut = ut, altitude = 80000, bodyName = "Kerbin" },
                parent.VesselPersistentId);
            Assert.True(created.Created, created.FailureReason);
            duringFlight?.Invoke();
            Recording seg = live.Recordings[segmentId];
            FlyOn(seg, Build("x", switchUT, Lko(500)));
            seg.RecordedVesselGuid = parent.RecordedVesselGuid;
            seg.VesselSnapshot = parent.VesselSnapshot;
            seg.GhostVisualSnapshot = parent.GhostVisualSnapshot;
            Orbiting(seg, 680000, 0.006);
            seg.TerminalStateValue = ending;
            seg.MergeState = MergeState.Immutable;
            Assert.True(TreeCommitService.CommitTree(live));
        }

        private int UsReap()
        {
            RewindPointReaper.ReleaseQuicksaveForTesting = _ => true;
            try { return RewindPointReaper.ReapOrphanedRPs(); }
            finally { RewindPointReaper.ResetTestOverrides(); }
        }

        // ------------------------------------------------------------------ the defect

        // catches: the later commit skipping the already-provisional slot head, so the new
        // switch-continuation tip is left Immutable and the rewind point is reaped.
        [Fact]
        public void UnfinishedSlot_LaterSwitchCommit_NewTipStaysOpen_RewindPointKept()
        {
            RewindPoint rp = UsCommitSeparatedProbe();
            logLines.Clear();

            SwFlyOnAndCommit(UsTree, "us-probe", "us-probe-on", "bp-us-sw1", 1500, 500, TerminalState.Orbiting);

            RecordingTree stored = Stored(UsTree);
            Assert.Equal("us-probe-on",
                EffectiveState.EffectiveTipRecordingId("us-probe", NoSupersedes));
            Assert.Equal(MergeState.CommittedProvisional, stored.Recordings["us-probe-on"].MergeState);
            Assert.False(RewindPointReaper.IsReapEligible(rp, NoSupersedes));
            Assert.Equal(0, UsReap());
            Assert.Single(ParsekScenario.Instance.RewindPoints);
            Assert.True(EffectiveState.IsUnfinishedFlight(stored.Recordings["us-probe"]));
            Assert.Contains(logLines, l => l.Contains("[UnfinishedFlights]")
                && l.Contains("CommitTree carried open slot to continuation tip rec=us-probe-on")
                && l.Contains("previousTip=us-probe")
                && l.Contains("reason=stableLeafUnconcluded"));
        }

        // catches: only the first later segment being carried (the second walks from a tip that is
        // itself a switch continuation).
        [Fact]
        public void UnfinishedSlot_SecondAndThirdLaterSegments_EachNewTipStaysOpen()
        {
            RewindPoint rp = UsCommitSeparatedProbe();
            SwFlyOnAndCommit(UsTree, "us-probe", "us-probe-on", "bp-us-sw1", 1500, 500, TerminalState.Orbiting);
            SwFlyOnAndCommit(UsTree, "us-probe-on", "us-probe-on2", "bp-us-sw2", 3000, 500, TerminalState.Orbiting);
            SwFlyOnAndCommit(UsTree, "us-probe-on2", "us-probe-on3", "bp-us-sw3", 4500, 500, TerminalState.Orbiting);

            Assert.Equal("us-probe-on3", EffectiveState.EffectiveTipRecordingId("us-probe", NoSupersedes));
            Assert.Equal(MergeState.CommittedProvisional, Stored(UsTree).Recordings["us-probe-on3"].MergeState);
            Assert.Equal(0, UsReap());
            Assert.Single(ParsekScenario.Instance.RewindPoints);
        }

        // catches: a crash of the flown-on probe closing the slot (a crash keeps it open for a retry).
        [Fact]
        public void UnfinishedSlot_LaterSegmentCrashes_SlotStaysOpen()
        {
            RewindPoint rp = UsCommitSeparatedProbe();
            SwFlyOnAndCommit(UsTree, "us-probe", "us-probe-on", "bp-us-sw1", 1500, 500, TerminalState.Destroyed);

            Assert.Equal(MergeState.CommittedProvisional, Stored(UsTree).Recordings["us-probe-on"].MergeState);
            Assert.Equal(0, UsReap());
        }

        // catches: the carry promoting every new tip regardless of how it ended; a recovery or a
        // landing concludes the slot, so the point (whose other slot is the closed focus slot) reaps.
        [Theory]
        [InlineData(TerminalState.Recovered)]
        [InlineData(TerminalState.Landed)]
        public void UnfinishedSlot_LaterSegmentEndsTheFlight_SlotConcludes_RewindPointReaps(TerminalState ending)
        {
            RewindPoint rp = UsCommitSeparatedProbe();
            logLines.Clear();
            SwFlyOnAndCommit(UsTree, "us-probe", "us-probe-on", "bp-us-sw1", 1500, 500, ending);

            Assert.Equal(MergeState.Immutable, Stored(UsTree).Recordings["us-probe-on"].MergeState);
            Assert.Contains(logLines, l => l.Contains("continuation tip rec=us-probe-on")
                && l.Contains("concludes the open slot"));
            Assert.True(RewindPointReaper.IsReapEligible(rp, NoSupersedes));
            Assert.Equal(1, UsReap());
        }

        // Mirror direction: a slot an earlier commit closed (the player's Seal writes the tip
        // Immutable) must not be re-opened by flying the vessel on later.
        // catches: the old tip promotion from an already-committed Immutable head re-opening a
        // sealed slot.
        [Fact]
        public void UnfinishedSlot_SealedBefore_LaterSwitchCommit_StaysClosed()
        {
            RewindPoint rp = UsCommitSeparatedProbe();
            Stored(UsTree).Recordings["us-probe"].MergeState = MergeState.Immutable;
            logLines.Clear();

            SwFlyOnAndCommit(UsTree, "us-probe", "us-probe-on", "bp-us-sw1", 1500, 500, TerminalState.Orbiting);

            Assert.Equal(MergeState.Immutable, Stored(UsTree).Recordings["us-probe-on"].MergeState);
            Assert.Contains(logLines, l => l.Contains("continuation tip rec=us-probe-on")
                && l.Contains("reason=slotClosedBefore"));
            Assert.True(RewindPointReaper.IsReapEligible(rp, NoSupersedes));
        }

        // A Stash keeps a stable leaf open for good: a stashed landed probe flown again and
        // landed again stays in Unfinished Flights.
        // catches: the carry's candidate-shape gate refusing a Landed tip before TryQualify's
        // stashed branch reads it.
        [Fact]
        public void UnfinishedSlot_StashedLandedSlot_LaterFlightLandsAgain_StaysOpen()
        {
            RewindPoint rp = UsCommitSeparatedProbe(TerminalState.Landed, SplitRuleV4.Version, chainedProbe: false);
            Assert.True(UnfinishedFlightStashHandler.TryStash(Stored(UsTree).Recordings["us-probe"], out string stashReason), stashReason);
            Assert.Equal(MergeState.CommittedProvisional, Stored(UsTree).Recordings["us-probe"].MergeState);
            logLines.Clear();

            SwFlyOnAndCommit(UsTree, "us-probe", "us-probe-on", "bp-us-sw1", 1500, 500, TerminalState.Landed);

            Assert.Equal(MergeState.CommittedProvisional, Stored(UsTree).Recordings["us-probe-on"].MergeState);
            Assert.Contains(logLines, l => l.Contains("CommitTree carried open slot to continuation tip rec=us-probe-on")
                && l.Contains("stashed=true") && l.Contains("reason=stashedStableLeaf"));
            Assert.Equal(0, UsReap());
        }

        // Split rules 1 to 3: the commit replaces the committed rows with the live copy, whose
        // MergeState predates a Seal pressed during the flight.
        // catches: the carry reading the open state from the live copy and re-opening the slot
        // the player sealed.
        [Fact]
        public void UnfinishedSlot_SealedDuringTheFlight_PreV4Row_StaysClosed()
        {
            RewindPoint rp = UsCommitSeparatedProbe(TerminalState.Orbiting, RecordingOptimizer.SplitRuleVersionBurnCuts,
                chainedProbe: false, secondOpenProbe: true);
            logLines.Clear();

            UsFlyOnAndCommit("us-probe", "us-probe-on", "bp-us-sw1", 1500, TerminalState.Orbiting, () =>
                Assert.True(UnfinishedFlightSealHandler.TrySeal(Stored(UsTree).Recordings["us-probe"], out string sealReason), sealReason));

            Assert.Equal(MergeState.Immutable, Stored(UsTree).Recordings["us-probe-on"].MergeState);
            Assert.Contains(logLines, l => l.Contains("continuation tip rec=us-probe-on")
                && l.Contains("previousStateFrom=committedInstance") && l.Contains("reason=slotClosedBefore"));
            Assert.Equal(MergeState.Immutable, Stored(UsTree).Recordings["us-probe"].MergeState);
        }

        // The mirror: a Stash pressed during the flight opens the slot the live copy still
        // shows closed.
        // catches: the carry reading the closed state from the live copy and closing the slot
        // the player stashed.
        [Fact]
        public void UnfinishedSlot_StashedDuringTheFlight_PreV4Row_StaysOpen()
        {
            RewindPoint rp = UsCommitSeparatedProbe(TerminalState.Landed, RecordingOptimizer.SplitRuleVersionBurnCuts,
                chainedProbe: false, secondOpenProbe: true);
            logLines.Clear();

            UsFlyOnAndCommit("us-probe", "us-probe-on", "bp-us-sw1", 1500, TerminalState.Orbiting, () =>
                Assert.True(UnfinishedFlightStashHandler.TryStash(Stored(UsTree).Recordings["us-probe"], out string stashReason), stashReason));

            Assert.Equal(MergeState.CommittedProvisional, Stored(UsTree).Recordings["us-probe-on"].MergeState);
            Assert.Contains(logLines, l => l.Contains("CommitTree carried open slot to continuation tip rec=us-probe-on")
                && l.Contains("previousStateFrom=committedInstance"));
            Assert.Equal(0, UsReap());
        }

        // The save-46 shape end to end: the slot head is a chain of two pieces, both
        // CommittedProvisional, and the vessel is flown on from the second piece.
        // catches: the carry starting its walk-back at the origin instead of the chain tip, or
        // the commit leaving the switch tip Immutable.
        [Fact]
        public void UnfinishedSlot_ChainedSlotHead_LaterSwitchCommit_StaysOpen()
        {
            RewindPoint rp = UsCommitSeparatedProbe(TerminalState.Orbiting, SplitRuleV4.Version, chainedProbe: true);
            string pieceId = UsProbeChainTip().RecordingId;
            logLines.Clear();

            SwFlyOnAndCommit(UsTree, pieceId, "us-probe-on", "bp-us-sw1", 2000, 500, TerminalState.Orbiting);

            Assert.Equal("us-probe-on", EffectiveState.EffectiveTipRecordingId("us-probe", NoSupersedes));
            Assert.Equal(MergeState.CommittedProvisional, Stored(UsTree).Recordings["us-probe-on"].MergeState);
            Assert.Contains(logLines, l => l.Contains("CommitTree carried open slot to continuation tip rec=us-probe-on")
                && l.Contains("previousTip=" + pieceId + " "));
            Assert.Equal(0, UsReap());
        }

        // ------------------------------------------------------------------ pure halves

        [Fact]
        public void DecideSlotContinuationTipCarry_Table()
        {
            var imm = new Recording { RecordingId = "t", MergeState = MergeState.Immutable };
            var cp = new Recording { RecordingId = "p", MergeState = MergeState.CommittedProvisional };
            var prevImm = new Recording { RecordingId = "q", MergeState = MergeState.Immutable };
            Assert.Equal(SlotContinuationTipCarry.QualifyNewTip,
                TreeCommitService.DecideSlotContinuationTipCarry(imm, true, cp));
            Assert.Equal(SlotContinuationTipCarry.SlotClosedBefore,
                TreeCommitService.DecideSlotContinuationTipCarry(imm, true, prevImm));
            Assert.Equal(SlotContinuationTipCarry.NoCommittedPredecessor,
                TreeCommitService.DecideSlotContinuationTipCarry(imm, true, null));
            Assert.Equal(SlotContinuationTipCarry.NoNewTip,
                TreeCommitService.DecideSlotContinuationTipCarry(imm, false, cp));
            Assert.Equal(SlotContinuationTipCarry.NoNewTip,
                TreeCommitService.DecideSlotContinuationTipCarry(cp, true, cp));
            Assert.Equal(SlotContinuationTipCarry.NoNewTip,
                TreeCommitService.DecideSlotContinuationTipCarry(null, true, cp));
        }

        // The measured save-46 shape: a slot head split into a chain [h0, h1] by an earlier commit,
        // a switch from h1 to a new segment, and a later chain piece appended after a commit.
        [Fact]
        public void FindPreviousCommittedSlotTip_WalksChainPiecesAndSwitchHops()
        {
            var tree = new RecordingTree { Id = "fp", TreeName = "fp", RootRecordingId = "h0" };
            tree.AddOrReplaceRecording(new Recording { RecordingId = "h0", ChainId = "c", ChainIndex = 0, ParentBranchPointId = "bp-rp" });
            tree.AddOrReplaceRecording(new Recording { RecordingId = "h1", ChainId = "c", ChainIndex = 1, ChildBranchPointId = "bp-sw" });
            tree.AddOrReplaceRecording(new Recording { RecordingId = "seg", ParentBranchPointId = "bp-sw" });
            tree.AddOrReplaceRecording(new Recording { RecordingId = "h2", ChainId = "c2", ChainIndex = 0, ParentBranchPointId = "bp-rp2" });
            tree.AddOrReplaceRecording(new Recording { RecordingId = "h3", ChainId = "c2", ChainIndex = 1 });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-sw", Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { "h1" }, ChildRecordingIds = new List<string> { "seg" },
            });
            var committed = new HashSet<string>(StringComparer.Ordinal) { "h0", "h1", "h2" };

            Assert.Equal("h1", TreeCommitService.FindPreviousCommittedSlotTip(
                tree.Recordings["seg"], tree, committed)?.RecordingId);
            Assert.Equal("h2", TreeCommitService.FindPreviousCommittedSlotTip(
                tree.Recordings["h3"], tree, committed)?.RecordingId);
            Assert.Null(TreeCommitService.FindPreviousCommittedSlotTip(
                tree.Recordings["h0"], tree, committed));
        }
    }
}
