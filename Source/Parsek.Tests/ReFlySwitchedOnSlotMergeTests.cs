using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A separated ship flown on from the Tracking Station before its separation is flown
    /// again (lane SWL-4, todo REFLY-FIRST-PIECE-STAYS). The slot's old flight is then two
    /// recordings, joined by a switch continuation:
    /// <code>
    ///   lab [10..400] --split(JointBreak, UT 100, RP written at 100.5)-- tender [100..115]
    ///   tender --VesselSwitchContinuation-- tender-on [130..200] --...-- tender-last [230..300]
    /// </code>
    /// The merge roots its closure at the last piece. The first piece starts half a second
    /// before the rewind UT (the coalesce window), so it is the splitter's to cut, and with
    /// a single body-fixed sample before the rewind point the cut is refused.
    /// </summary>
    [Collection("Sequential")]
    public class ReFlySwitchedOnSlotMergeTests : IDisposable
    {
        private const string TreeId = "tree_so";
        private const string SplitBp = "bp_so_split";
        private const string SwitchBp = "bp_so_switch";
        private const string SecondSwitchBp = "bp_so_switch2";
        private const string RpId = "rp_so";
        private const double SeparationUT = 100.0;
        private const double RewindUT = 100.5;
        private const uint LabPid = 10u;
        private const uint TenderPid = 20u;
        private const uint TenderRespawnedPid = 21u;

        private readonly List<string> logLines = new List<string>();
        private readonly bool priorParsekLogSuppress;
        private readonly bool priorStoreSuppress;

        public ReFlySwitchedOnSlotMergeTests()
        {
            priorParsekLogSuppress = ParsekLog.SuppressLogging;
            priorStoreSuppress = RecordingStore.SuppressLogging;
            ResetAll();
            ParsekLog.SuppressLogging = false;
            RecordingStore.SuppressLogging = true;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MergeJournalOrchestrator.DurableSaveForTesting = label => { };
        }

        public void Dispose()
        {
            ResetAll();
            ParsekLog.SuppressLogging = priorParsekLogSuppress;
            RecordingStore.SuppressLogging = priorStoreSuppress;
        }

        private static void ResetAll()
        {
            RecordingTreeSplitter.SplitFaultForTesting = null;
            MergeJournalOrchestrator.ResetTestOverrides();
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
        }

        // ---------- the flight ----------------------------------------------

        private static TrajectoryPoint P(double ut) => new TrajectoryPoint { ut = ut, bodyName = "Kerbin" };

        private static Recording Rec(string id, uint pid, params double[] uts)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = pid == LabPid ? "Lab" : "Tender",
                TreeId = TreeId,
                VesselPersistentId = pid,
                MergeState = MergeState.Immutable,
                TerminalStateValue = TerminalState.Orbiting,
            };
            foreach (double ut in uts) rec.Points.Add(P(ut));
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = uts[0],
                endUT = uts[uts.Length - 1],
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = uts.Select(P).ToList(),
            });
            return rec;
        }

        /// <summary>The recorder's shape for a ship that came off a parent: Relative while it is
        /// near, with body-fixed samples; <paramref name="beforeRewind"/> of them before the
        /// rewind UT.</summary>
        private static Recording SeparatedTender(int beforeRewind)
        {
            double[] uts = beforeRewind <= 1
                ? new[] { SeparationUT, RewindUT, 105.0, 115.0 }
                : new[] { SeparationUT, 100.25, RewindUT, 105.0, 115.0 };
            Recording rec = Rec("tender", TenderPid, uts);
            TrackSection section = rec.TrackSections[0];
            section.referenceFrame = ReferenceFrame.Relative;
            section.anchorRecordingId = "lab";
            section.bodyFixedFrames = uts.Skip(beforeRewind == 0 ? 1 : 0).Select(P).ToList();
            rec.TrackSections[0] = section;
            rec.ParentAnchorRecordingId = "lab";
            rec.ParentBranchPointId = SplitBp;
            rec.ChildBranchPointId = SwitchBp;
            rec.TerminalStateValue = TerminalState.Orbiting;
            return rec;
        }

        private static BranchPoint Bp(string id, BranchPointType type, double ut, string parent, string child)
            => new BranchPoint
            {
                Id = id, Type = type, UT = ut,
                ParentRecordingIds = new List<string> { parent },
                ChildRecordingIds = new List<string> { child },
            };

        /// <summary>Installs the lab, the tender's three pieces and the finished new attempt.
        /// Returns the marker as the session holds it at the merge.</summary>
        private static ReFlySessionMarker InstallFlight(
            Recording firstPiece, out ParsekScenario scenario, string rewindPointBp = SplitBp,
            uint laterPid = TenderPid)
        {
            Recording lab = Rec("lab", LabPid, 10.0, 100.0, 400.0);
            lab.ChildBranchPointId = SplitBp;
            Recording second = Rec("tender-on", laterPid, 130.0, 150.0, 200.0);
            second.ParentBranchPointId = SwitchBp;
            second.ChildBranchPointId = SecondSwitchBp;
            Recording last = Rec("tender-last", laterPid, 230.0, 250.0, 300.0);
            last.ParentBranchPointId = SecondSwitchBp;
            Recording attempt = Rec("attempt", TenderPid, RewindUT, 120.0, 180.0);
            attempt.MergeState = MergeState.NotCommitted;
            attempt.CreatingSessionId = "sess_so";
            attempt.ProvisionalForRpId = RpId;
            attempt.ParentBranchPointId = SplitBp;
            attempt.SupersedeTargetId = "tender-last";
            attempt.TerminalStateValue = TerminalState.Destroyed;

            var tree = new RecordingTree
            {
                Id = TreeId,
                TreeName = "Lab mission",
                RootRecordingId = "lab",
                BranchPoints = new List<BranchPoint>
                {
                    Bp(SplitBp, BranchPointType.JointBreak, SeparationUT, "lab", "tender"),
                    Bp(SwitchBp, BranchPointType.VesselSwitchContinuation, 130.0, "tender", "tender-on"),
                    Bp(SecondSwitchBp, BranchPointType.VesselSwitchContinuation, 230.0, "tender-on", "tender-last"),
                },
            };
            foreach (Recording rec in new[] { lab, firstPiece, second, last, attempt })
            {
                RecordingStore.AddRecordingWithTreeForTesting(rec);
                tree.AddOrReplaceRecording(rec);
            }
            RecordingStore.AddCommittedTreeForTesting(tree);

            var marker = new ReFlySessionMarker
            {
                SessionId = "sess_so",
                TreeId = TreeId,
                ActiveReFlyRecordingId = "attempt",
                OriginChildRecordingId = "tender",
                SupersedeTargetId = "tender-last",
                RewindPointId = RpId,
                InvokedUT = RewindUT,
                RewindPointUT = RewindUT,
            };
            scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>
                {
                    new RewindPoint
                    {
                        RewindPointId = RpId,
                        BranchPointId = rewindPointBp,
                        UT = RewindUT,
                        ChildSlots = new List<ChildSlot>
                        {
                            new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "lab", Controllable = true },
                            new ChildSlot { SlotIndex = 1, OriginChildRecordingId = "tender", Controllable = true },
                        },
                    },
                },
                ActiveReFlySessionMarker = marker,
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
            return marker;
        }

        private static Recording Committed(string id)
            => RecordingStore.CommittedRecordings.First(r => r.RecordingId == id);

        private static string[] Replaced(ParsekScenario scenario)
        {
            Assert.All(scenario.RecordingSupersedes, r => Assert.Equal("attempt", r.NewRecordingId));
            return scenario.RecordingSupersedes.Select(r => r.OldRecordingId)
                .OrderBy(id => id, StringComparer.Ordinal).ToArray();
        }

        // ---------- the merge ------------------------------------------------

        [Theory]
        [InlineData(TenderPid)]
        [InlineData(TenderRespawnedPid)]
        public void SplitRefusedOnTheFirstPiece_EveryPieceOfTheShipIsReplaced_TheLabIsNot(uint laterPid)
        {
            // catches: the merge replacing the later pieces only, so the first stretch of the
            // old flight stays in the timeline beside the new one.
            ReFlySessionMarker marker = InstallFlight(
                SeparatedTender(beforeRewind: 0), out ParsekScenario scenario, laterPid: laterPid);

            Assert.True(RecordingTreeSplitter.RerootWholeSupersedeAtSeparationPiece(
                marker, Committed("tender"), scenario, "SplitAtUT_Guarded", RewindUT));
            Assert.Equal("tender", marker.SupersedeTargetId);
            Assert.Contains(logLines, l => l.Contains("[Splitter]")
                && l.Contains("closure root moved from 'tender-last' to the vessel's first piece 'tender'")
                && l.Contains("cause=SplitAtUT_Guarded") && l.Contains("bp=" + SplitBp));

            SupersedeCommit.AppendRelations(marker, Committed("attempt"), scenario);

            Assert.Equal(new[] { "tender", "tender-last", "tender-on" }, Replaced(scenario));
        }

        [Theory]
        [InlineData(0)] // red before 2026-12-31: no body-fixed sample before the rewind point refused the cut
        [InlineData(1)] // red before 2026-12-29: one sample before the rewind point refused the cut
        [InlineData(2)]
        public void FirstPieceCanBeCut_ItsStartStays_TheRestIsReplaced(int beforeRewind)
        {
            ReFlySessionMarker marker = InstallFlight(
                SeparatedTender(beforeRewind), out ParsekScenario scenario);

            var split = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, scenario);

            Assert.False(split.Skipped, split.SkipReason);
            Assert.Equal(split.TipRecordingId, marker.SupersedeTargetId);
            SupersedeCommit.AppendRelations(marker, Committed("attempt"), scenario);
            Assert.Equal(
                new[] { split.TipRecordingId, "tender-last", "tender-on" }
                    .OrderBy(id => id, StringComparer.Ordinal).ToArray(),
                Replaced(scenario));
        }

        [Fact]
        public void APieceOlderThanTheSeparation_IsCut_ItsHistoryStays_TheShipShowsOnce()
        {
            // The rewind point belongs to a LATER separation, which the ship flew through. The
            // flight before it must stay, the part after it is what the new flight replaces.
            // catches (red before 2026-12-31): the cut refused, the whole piece kept, and the ship
            // drawn twice from the rewind point on.
            ReFlySessionMarker marker = InstallFlight(
                SeparatedTender(beforeRewind: 0), out ParsekScenario scenario,
                rewindPointBp: "bp_later_separation");

            var split = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, scenario);

            Assert.False(split.Skipped, split.SkipReason);
            Assert.Equal("tender", split.HeadRecordingId);
            Recording head = Committed("tender");
            Assert.Equal(SeparationUT, head.StartUT);
            Assert.True(head.EndUT <= RewindUT + 1e-6, "the kept piece ends at " + head.EndUT);
            SupersedeCommit.AppendRelations(marker, Committed("attempt"), scenario);
            Assert.Equal(
                new[] { split.TipRecordingId, "tender-last", "tender-on" }
                    .OrderBy(id => id, StringComparer.Ordinal).ToArray(),
                Replaced(scenario));
        }

        // The section of the piece starts before the cut, its first sample lies after it, so there is
        // no older flight to keep and nothing to cut. catches: the cut refused because nothing lies
        // before it, and the piece then kept because its section starts before it.
        [Theory]
        [InlineData("bp_later_separation", ReferenceFrame.Absolute)]
        [InlineData("bp_later_separation", ReferenceFrame.Relative)]
        [InlineData(SplitBp, ReferenceFrame.Absolute)]
        [InlineData(SplitBp, ReferenceFrame.Relative)]
        public void APieceWhoseFirstSampleLiesAfterTheCut_IsReplacedWhole(string rewindPointBp, ReferenceFrame frame)
        {
            Recording rec = Rec("tender", TenderPid, 100.6, 105.0, 115.0);
            TrackSection section = rec.TrackSections[0];
            section.startUT = SeparationUT;
            section.referenceFrame = frame;
            if (frame == ReferenceFrame.Relative)
            {
                section.anchorRecordingId = "lab";
                section.bodyFixedFrames = section.frames.ToList();
                rec.ParentAnchorRecordingId = "lab";
            }
            rec.TrackSections[0] = section;
            rec.ParentBranchPointId = SplitBp;
            rec.ChildBranchPointId = SwitchBp;
            rec.TerminalStateValue = TerminalState.Orbiting;
            ReFlySessionMarker marker = InstallFlight(rec, out ParsekScenario scenario, rewindPointBp);

            var split = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, scenario);

            Assert.True(split.Skipped);
            Assert.Equal("SplitAtUT_Guarded", split.SkipReason);
            Assert.Equal("tender", marker.SupersedeTargetId);
            Assert.Equal(SeparationUT, Assert.Single(Committed("tender").TrackSections).startUT);
            SupersedeCommit.AppendRelations(marker, Committed("attempt"), scenario);
            Assert.Equal(new[] { "tender", "tender-last", "tender-on" }, Replaced(scenario));
        }

        [Theory]
        [InlineData(100.0, true)]        // all of the piece lies after the cut
        [InlineData(100.4, false)]       // 0.4 s of it lies before
        [InlineData(double.NaN, false)]  // the finisher's stage without a split
        public void APieceOfALaterSeparation_IsReplacedWholeOnlyWhenNothingOfItIsOlder(double cutUT, bool moved)
        {
            ReFlySessionMarker marker = InstallFlight(
                SeparatedTender(beforeRewind: 0), out ParsekScenario scenario,
                rewindPointBp: "bp_later_separation");

            Assert.Equal(moved, RecordingTreeSplitter.RerootWholeSupersedeAtSeparationPiece(
                marker, Committed("tender"), scenario, "test", cutUT));

            Assert.Equal(moved ? "tender" : "tender-last", marker.SupersedeTargetId);
            Assert.Contains(logLines, l => moved
                ? l.Contains("nothing in it lies before the cut")
                : l.Contains("[WARN][Splitter]") && l.Contains("stretch ancestor 'tender' keeps its place")
                    && l.Contains("found=True"));
        }

        [Fact]
        public void PieceThatEndsBeforeTheRewindPoint_IsKept()
        {
            // The first piece lies wholly before the rewind UT: it is not part of what is flown
            // again.
            Recording first = Rec("tender", TenderPid, SeparationUT, 100.2, 100.4);
            first.ParentBranchPointId = SplitBp;
            first.ChildBranchPointId = SwitchBp;
            ReFlySessionMarker marker = InstallFlight(first, out ParsekScenario scenario);

            Assert.True(RecordingTreeSplitter.SplitOriginAtRewindUT(marker, scenario).Skipped);

            Assert.Equal("tender-last", marker.SupersedeTargetId);
            SupersedeCommit.AppendRelations(marker, Committed("attempt"), scenario);
            Assert.Equal(new[] { "tender-last", "tender-on" }, Replaced(scenario));
        }

        [Fact]
        public void FinisherThatSkipsTheSplit_AlsoReplacesTheFirstPiece()
        {
            // The journal finisher's second stage hides the whole old flight instead of cutting
            // it; the piece it would have cut is part of that flight.
            InstallFlight(SeparatedTender(beforeRewind: 2), out ParsekScenario scenario);
            scenario.ActiveMergeJournal = new MergeJournal
            {
                JournalId = "mj_so",
                SessionId = "sess_so",
                TreeId = TreeId,
                Phase = MergeJournal.Phases.TreeMerge,
                StartedRealTime = "2026-12-27T10:00:00.0000000Z",
            };
            RecordingTreeSplitter.SplitFaultForTesting =
                rec => throw new InvalidOperationException("synthetic split failure");

            Assert.True(MergeJournalOrchestrator.RunFinisher());

            Assert.Equal(new[] { "tender", "tender-last", "tender-on" }, Replaced(scenario));
            Assert.Contains(logLines, l => l.Contains("[Splitter]") && l.Contains("cause=SplitSkipped"));
        }

        // ---------- the decision ---------------------------------------------

        [Fact]
        public void StartsAtRewindPointSeparation_ReadsTheChainHead_AndNeedsBothLinks()
        {
            var rp = new RewindPoint { RewindPointId = RpId, BranchPointId = SplitBp };
            var head = new Recording
            {
                RecordingId = "h", ChainId = "c", ChainIndex = 0, ParentBranchPointId = SplitBp,
            };
            var later = new Recording { RecordingId = "l", ChainId = "c", ChainIndex = 1 };
            var tree = new RecordingTree { Id = TreeId };
            tree.AddOrReplaceRecording(head);
            tree.AddOrReplaceRecording(later);

            Assert.True(RecordingTreeSplitter.StartsAtRewindPointSeparation(head, tree, rp));
            Assert.True(RecordingTreeSplitter.StartsAtRewindPointSeparation(later, tree, rp));
            Assert.False(RecordingTreeSplitter.StartsAtRewindPointSeparation(
                new Recording { RecordingId = "launch" }, tree, rp));
            Assert.False(RecordingTreeSplitter.StartsAtRewindPointSeparation(
                new Recording { RecordingId = "launch" }, tree, new RewindPoint()));
            Assert.False(RecordingTreeSplitter.StartsAtRewindPointSeparation(head, tree, null));
            Assert.False(RecordingTreeSplitter.StartsAtRewindPointSeparation(null, tree, rp));
        }

        [Fact]
        public void Reroot_WithoutARewindPointOrAncestor_LeavesTheRootAlone()
        {
            ReFlySessionMarker marker = InstallFlight(
                SeparatedTender(beforeRewind: 0), out ParsekScenario scenario);
            Assert.False(RecordingTreeSplitter.RerootWholeSupersedeAtSeparationPiece(
                marker, null, scenario, "test"));

            scenario.RewindPoints.Clear();
            Assert.False(RecordingTreeSplitter.RerootWholeSupersedeAtSeparationPiece(
                marker, Committed("tender"), scenario, "test"));
            Assert.False(RecordingTreeSplitter.RerootWholeSupersedeAtSeparationPiece(
                marker, Committed("tender"), null, "test"));
            Assert.Equal("tender-last", marker.SupersedeTargetId);

            marker.RewindPointUT = double.NaN;
            Assert.False(RecordingTreeSplitter.RerootWholeSupersedeAtSpanningAncestor(marker, scenario));
            Assert.False(RecordingTreeSplitter.RerootWholeSupersedeAtSpanningAncestor(null, scenario));
        }
    }
}
