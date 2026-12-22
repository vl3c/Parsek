using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// PREDICTED-DROP-LOST-AT-COMMIT-SELF-SUPERSEDE (save 46, Jool 2 fly-by): a committed probe row
    /// ending in a predicted tail is flown on through a switch continuation. The takeover drops the
    /// tail on the live copy only; the commit keeps the committed version-4 row whole and took only
    /// the child link, so the row kept its predicted tail past the continuation's start (all seven
    /// parent rows of the save). The commit now makes the link's predicted-part drop (design 5.4)
    /// on the kept row too, through the real <see cref="TreeCommitService.CommitTree"/>.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        private const double SwpTailEnd = 50000;

        /// <summary>A switch-link row (<see cref="SwRow"/>, UT 0 to 1000) whose ending is a predicted
        /// orbit to <see cref="SwpTailEnd"/>, the shape the finalizer leaves on a probe Parsek stopped
        /// watching.</summary>
        private static Recording SwpRowWithPredictedTail(string id, TerminalState terminal = TerminalState.Orbiting)
        {
            Recording r = SwRow(id, SwTransportPid, SwTransportGuid, 0, 1000);
            r.TerminalStateValue = terminal;
            r.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 1000, endUT = SwpTailEnd, bodyName = "Kerbin", semiMajorAxis = 680000, eccentricity = 0.006,
                meanAnomalyAtEpoch = 1.0, epoch = 1000, isPredicted = true,
            });
            r.ExplicitEndUT = SwpTailEnd;
            r.TerminalPredicted = true;
            return r;
        }

        /// <summary><see cref="SwFlyOnAndCommit"/> with the takeover the real restore makes first
        /// (<c>TryTakeCommittedTreeForSpawnedVesselRestore</c>): the live copy's predicted ending is
        /// dropped at the switch UT, then the switch continuation is flown and committed.</summary>
        private static void SwpTakeOverFlyOnAndCommit(string treeId, string parentId, string segmentId, string bpId,
            double switchUT, double seconds)
        {
            RecordingTree live = LiveCopy(Stored(treeId));
            Recording parent = Stored(treeId).Recordings[parentId];
            foreach (Recording r in live.Recordings.Values)
            {
                Recording c = Stored(treeId).Recordings[r.RecordingId];
                r.VesselSnapshot = c.VesselSnapshot;
                r.GhostVisualSnapshot = c.GhostVisualSnapshot;
            }
            PredictedEndingTakeover.DropPredictedEndingForTakeover(live.Recordings[parentId], switchUT, "switch-link cell");
            var created = SwitchSegmentBuilder.CreateSwitchContinuationSegment(live, parentId, parent.VesselPersistentId,
                parent.VesselName, switchUT, SwitchSegmentEntryReason.TrackingStationFly, Guid.NewGuid(), Guid.NewGuid(),
                segmentId, bpId, ut => new TrajectoryPoint { ut = ut, altitude = 80000, bodyName = "Kerbin" },
                parent.VesselPersistentId);
            Assert.True(created.Created, created.FailureReason);
            Recording seg = live.Recordings[segmentId];
            FlyOn(seg, Build("x", switchUT, Lko(seconds)));
            seg.RecordedVesselGuid = parent.RecordedVesselGuid;
            seg.VesselSnapshot = parent.VesselSnapshot;
            seg.GhostVisualSnapshot = parent.GhostVisualSnapshot;
            Orbiting(seg, 680000, 0.006);
            seg.MergeState = MergeState.Immutable;
            Assert.True(TreeCommitService.CommitTree(live));
        }

        private static void AssertEndsAtItsLastFlownSample(Recording row, double lastFlown)
        {
            Assert.Equal(lastFlown, row.EndUT, 3);
            Assert.DoesNotContain(row.OrbitSegments, s => s.isPredicted && s.endUT > lastFlown + 1e-6);
            Assert.Equal(lastFlown, row.ExplicitEndUT, 3);
        }

        // The defect: the committed row keeps the predicted tail its live copy dropped, so it runs
        // 48,500 s past the continuation that flies its ship on.
        // catches: the commit keeping the committed row whole without the link's predicted drop
        // (fails on the code before the fix: EndUT 50000), or the drop touching the terminal fields
        // that 5.4 keeps as commit evidence.
        // Review of PR 3385: the row keeps its terminal fields (commit evidence), so a taken-over
        // predicted crash or touchdown must not play as an ending at the take-over point. It is a
        // linked old tip (LinkedOldTip, the predicate the chain append's old tip answers to), so the
        // past-end path plays no explosion.
        // catches: a Destroyed row exploding mid-air at its last flown sample, a predicted Landed
        // playing its touchdown there (both fail with the switch-link half of LinkedOldTip removed).
        [Theory]
        [InlineData(TerminalState.Orbiting)]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Landed)]
        public void SwitchLinkPredicted_TakenOverRow_EndsWhereItsContinuationTakesOver(TerminalState terminal)
        {
            CommitThroughTheRealPath(SwTree("tsp", "ship", SwpRowWithPredictedTail("ship", terminal)));
            CommittedListOptimizer.RunOptimizationPass();
            Recording ship = Stored("tsp").Recordings["ship"];
            Assert.Equal(SwpTailEnd, ship.EndUT, 3);

            SwpTakeOverFlyOnAndCommit("tsp", "ship", "ship-on", SwBp, 1500, 500);

            RecordingTree t = Stored("tsp");
            Assert.Same(ship, t.Recordings["ship"]);
            Assert.Equal(SwBp, ship.ChildBranchPointId);
            AssertEndsAtItsLastFlownSample(ship, 1000);
            Assert.True(ship.EndUT <= t.Recordings["ship-on"].StartUT);
            Assert.Equal(terminal, ship.TerminalStateValue);
            Assert.True(ship.TerminalPredicted);
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]") && l.Contains("kept rec=ship drops its predicted part")
                && l.Contains("'ship-on'"));

            Assert.True(LinkedOldTip.Is(ship, t.Recordings.Values));
            Assert.True(RecordingChainQueries.IsLinkedOldTip(ship));
            Assert.False(GhostPlaybackEngine.ShouldPlayEndingEffectsAtPastEnd(
                new TrajectoryPlaybackFlags { endIsLinkedOldTip = RecordingChainQueries.IsLinkedOldTip(ship) }));
            Assert.False(RecordingChainQueries.IsLinkedOldTip(t.Recordings["ship-on"]));
        }

        // A row that already holds its link is organized (design 14.1): the next commit leaves it as
        // it is, a predicted tail a build before the fix kept included. It still plays no ending.
        // catches: a later commit trimming an organized committed row (review of PR 3385).
        [Fact]
        public void SwitchLinkPredicted_LinkedRowStillHoldingItsTail_IsLeftAsItIs()
        {
            CommitThroughTheRealPath(SwTree("tsp", "ship", SwRow("ship", SwTransportPid, SwTransportGuid, 0, 1000)));
            CommittedListOptimizer.RunOptimizationPass();
            SwFlyOnAndCommit("tsp", "ship", "ship-on", SwBp, 1500, 500, TerminalState.Orbiting);
            Recording ship = Stored("tsp").Recordings["ship"];
            Assert.Equal(SwBp, ship.ChildBranchPointId);
            // The shape save 46 holds: the linked row still ends in its predicted tail.
            ship.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 1000, endUT = SwpTailEnd, bodyName = "Kerbin", semiMajorAxis = 680000, eccentricity = 0.006,
                meanAnomalyAtEpoch = 1.0, epoch = 1000, isPredicted = true,
            });
            ship.ExplicitEndUT = SwpTailEnd;
            ship.TerminalPredicted = true;
            ship.FilesDirty = false;
            logLines.Clear();

            SwFlyOnAndCommit("tsp", "ship-on", "ship-on2", "bp-switch2", 3000, 500, TerminalState.Orbiting);

            Recording after = Stored("tsp").Recordings["ship"];
            Assert.Equal(SwpTailEnd, after.EndUT, 3);
            Assert.Contains(after.OrbitSegments, s => s.isPredicted && s.endUT == SwpTailEnd);
            Assert.Equal(SwBp, after.ChildBranchPointId);
            Assert.DoesNotContain(logLines, l => l.Contains("rec=ship ") && l.Contains("predicted part"));
            Assert.True(LinkedOldTip.Is(after, Stored("tsp").Recordings.Values));
        }

        private const string SwpJeb = "Jebediah Kerman";

        private static List<GameAction> SwpCrewRows(GameActionType type, string recordingId)
            => Ledger.Actions.Where(a => a.Type == type && a.RecordingId == recordingId).ToList();

        // Review of PR 3385: a crewed lander on a crash course is committed with a predicted Destroyed
        // (owner ruling Q6c: the crew Dead, a Dead KerbalAssignment row and the kerbal-death penalty),
        // flown on before the impact through Tracking Station Fly, and committed again. The commit keeps
        // the committed row, so the replace path's crew-row retire never runs for it; the drop must take
        // the deaths the dropped crash decided with it, as the chain append's old tip does. The kerbal-
        // death penalty stays (review 2): it is filed only from a reputation loss stock really applied
        // under the recording's tag (here a VesselLoss of something else the recording lost, sequence A),
        // never for the predicted crash itself, so retiring it would hand back reputation stock took.
        // catches: the kept row losing its predicted crash but keeping the Dead crew answer or the Dead row
        // (a permanent death for a kerbal the continuation shows aboard), the death respawn stamp of that
        // death left on the row, or the real penalty retired. A crewed predicted orbit has no death, and
        // its crew rows are filed again as a chain middle's.
        [Theory]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Orbiting)]
        public void SwitchLinkPredicted_CrewedTakenOverRow_TheDroppedEndingsCrewRowsGo(TerminalState terminal)
        {
            bool suppressed = KspStatePatcher.SuppressUnityCallsForTesting;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            LedgerOrchestrator.ResetForTesting();
            try
            {
                Recording row = SwpRowWithPredictedTail("ship", terminal);
                foreach (ConfigNode snapshot in new[] { row.VesselSnapshot, row.GhostVisualSnapshot })
                {
                    ConfigNode pod = snapshot.AddNode("PART");
                    pod.AddValue("persistentId", "100000");
                    pod.AddValue("crew", SwpJeb);
                }
                if (terminal == TerminalState.Destroyed)
                {
                    row.VesselDestroyed = true;
                    var loss = new GameStateEvent
                    {
                        ut = SwpTailEnd, eventType = GameStateEventType.ReputationChanged,
                        key = KerbalDeathRepPenalty.VesselLossEventKey, valueBefore = 0.0, valueAfter = -10.0,
                        recordingId = "ship",
                    };
                    GameStateStore.AddEvent(ref loss);
                }
                CommitThroughTheRealPath(SwTree("tsc", "ship", row));
                CommittedListOptimizer.RunOptimizationPass();
                LedgerOrchestrator.NotifyLedgerTreeCommitted(Stored("tsc"));
                Recording ship = Stored("tsc").Recordings["ship"];
                KerbalEndState before = terminal == TerminalState.Destroyed ? KerbalEndState.Dead : KerbalEndState.Aboard;
                Assert.Equal(before, ship.CrewEndStates[SwpJeb]);
                Assert.Equal(before, SwpCrewRows(GameActionType.KerbalAssignment, "ship").Single().KerbalEndStateField);
                Assert.Equal(terminal == TerminalState.Destroyed ? 1 : 0,
                    SwpCrewRows(GameActionType.ReputationPenalty, "ship").Count);
                if (terminal == TerminalState.Destroyed)
                {
                    ship.CrewDeathRespawns = true;
                    ship.CrewDeathRespawnSeconds = 3600;
                }

                SwpTakeOverFlyOnAndCommit("tsc", "ship", "ship-on", SwBp, 1500, 500);
                LedgerOrchestrator.NotifyLedgerTreeCommitted(Stored("tsc"));

                Assert.Same(ship, Stored("tsc").Recordings["ship"]);
                AssertEndsAtItsLastFlownSample(ship, 1000);
                Assert.Equal(terminal, ship.TerminalStateValue);
                Assert.False(ship.CrewDeathRespawns.HasValue);
                // Read again as the chain middle it now is: never Dead, never Aboard from the kept terminal.
                Assert.Equal(KerbalEndState.Unknown, ship.CrewEndStates[SwpJeb]);
                GameAction assignment = SwpCrewRows(GameActionType.KerbalAssignment, "ship").Single();
                Assert.Equal(KerbalEndState.Unknown, assignment.KerbalEndStateField);
                Assert.Equal(terminal == TerminalState.Destroyed ? 1 : 0,
                    SwpCrewRows(GameActionType.ReputationPenalty, "ship").Count);
                Assert.Equal(KerbalEndState.Aboard,
                    SwpCrewRows(GameActionType.KerbalAssignment, "ship-on").Single().KerbalEndStateField);
                Assert.Contains(logLines, l => l.Contains("[LedgerOrchestrator]")
                    && l.Contains("predicted ending of kept recording='ship' taken over")
                    && l.Contains("kept 0 recorded death row(s) and "
                        + (terminal == TerminalState.Destroyed ? "1" : "0") + " death penalty row(s)"));
            }
            finally
            {
                LedgerOrchestrator.ResetForTesting();
                KspStatePatcher.ResetForTesting();
                KspStatePatcher.SuppressUnityCallsForTesting = suppressed;
            }
        }

        private const string SwpBill = "Bill Kerman";
        private const uint SwpBillSeat = 101111;

        /// <summary>A ship snapshot: Jeb in the pod, and Bill in a cabin when <paramref name="withBill"/>.</summary>
        private static ConfigNode SwpTwoSeatSnapshot(bool withBill)
        {
            var v = new ConfigNode("VESSEL");
            ConfigNode pod = v.AddNode("PART");
            pod.AddValue("persistentId", "100000");
            pod.AddValue("crew", SwpJeb);
            if (withBill)
            {
                ConfigNode cabin = v.AddNode("PART");
                cabin.AddValue("persistentId", SwpBillSeat.ToString(System.Globalization.CultureInfo.InvariantCulture));
                cabin.AddValue("crew", SwpBill);
            }
            return v;
        }

        // Review 2 of PR 3385, sequence B: Bill's cabin is destroyed for real (KSP destroyed his part,
        // owner ruling Q6b) before the ship falls on into a predicted crash; Jeb dies only in the
        // forecast. The ship is flown on before the impact. Jeb's death goes with the dropped crash;
        // Bill's is the recording's own and stays: his Dead row is kept, he reads Dead again on the
        // linked old tip, and the death respawn stamp (it belongs to the deaths that remain) stays.
        // catches: a recorded death retired with the forecast (his death gone from the career), the
        // linked old tip reading it Unknown (the refile and the next load re-derive his row from that),
        // or the respawn stamp of a remaining death cleared.
        [Fact]
        public void SwitchLinkPredicted_RecordedPartDeath_StaysThroughTheTakeover()
        {
            bool suppressed = KspStatePatcher.SuppressUnityCallsForTesting;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            LedgerOrchestrator.ResetForTesting();
            try
            {
                Recording row = SwpRowWithPredictedTail("ship", TerminalState.Destroyed);
                row.GhostVisualSnapshot = SwpTwoSeatSnapshot(true);
                row.VesselSnapshot = SwpTwoSeatSnapshot(false);
                row.PartEvents.Add(new PartEvent
                {
                    ut = 500, partPersistentId = SwpBillSeat, eventType = PartEventType.Destroyed, partName = "cabin",
                });
                row.VesselDestroyed = true;
                CommitThroughTheRealPath(SwTree("tsb", "ship", row));
                CommittedListOptimizer.RunOptimizationPass();
                LedgerOrchestrator.NotifyLedgerTreeCommitted(Stored("tsb"));
                Recording ship = Stored("tsb").Recordings["ship"];
                Assert.Equal(KerbalEndState.Dead, ship.CrewEndStates[SwpJeb]);
                Assert.Equal(KerbalEndState.Dead, ship.CrewEndStates[SwpBill]);
                ship.CrewDeathRespawns = true;
                ship.CrewDeathRespawnSeconds = 3600;

                SwpTakeOverFlyOnAndCommit("tsb", "ship", "ship-on", SwBp, 1500, 500);
                LedgerOrchestrator.NotifyLedgerTreeCommitted(Stored("tsb"));

                Assert.Same(ship, Stored("tsb").Recordings["ship"]);
                AssertEndsAtItsLastFlownSample(ship, 1000);
                Assert.Equal(KerbalEndState.Dead, ship.CrewEndStates[SwpBill]);
                Assert.Equal(KerbalEndState.Unknown, ship.CrewEndStates[SwpJeb]);
                Assert.Equal(KerbalEndState.Dead, SwpCrewRows(GameActionType.KerbalAssignment, "ship")
                    .Single(a => a.KerbalName == SwpBill).KerbalEndStateField);
                Assert.Equal(KerbalEndState.Unknown, SwpCrewRows(GameActionType.KerbalAssignment, "ship")
                    .Single(a => a.KerbalName == SwpJeb).KerbalEndStateField);
                Assert.True(ship.CrewDeathRespawns.HasValue && ship.CrewDeathRespawns.Value);
                Assert.Equal(3600, ship.CrewDeathRespawnSeconds);
                Assert.Equal(KerbalEndState.Aboard, SwpCrewRows(GameActionType.KerbalAssignment, "ship-on")
                    .Single(a => a.KerbalName == SwpJeb).KerbalEndStateField);
                Assert.Contains(logLines, l => l.Contains("[LedgerOrchestrator]")
                    && l.Contains("predicted ending of kept recording='ship' taken over")
                    && l.Contains("retired 1 crew assignment row(s) (1 Dead); kept 1 recorded death row(s)"));
            }
            finally
            {
                LedgerOrchestrator.ResetForTesting();
                KspStatePatcher.ResetForTesting();
                KspStatePatcher.SuppressUnityCallsForTesting = suppressed;
            }
        }

        // The chain append's mirror (ASR-6's crewed step, 2026-12-21): a crewed old tip committed on a
        // predicted crash is taken over and flown on as the same recording, so the commit appends a
        // chain piece cut from the live copy at the commit end. The cut's ledger retag moves the
        // deaths past the cut onto the appended piece, where they deduped the piece's own rows and,
        // with no respawn stamp there, made the deaths permanent. The link retires them from the
        // piece too.
        // With a recorded death (review 2: Bill's cabin destroyed for real before the seam) and a real
        // VesselLoss penalty under the row's tag, the cut moved Bill's Dead row and the penalty onto the
        // piece too: both go back to the old tip, where Bill reads Dead again.
        // catches: the old tip's predicted-crash deaths surviving on the appended piece (the flight
        // flies them on), or on the old tip; a recorded death or a real penalty retired or left on
        // the piece.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ChainAppendPredicted_CrewedOldTip_TheDroppedCrashsDeathsGoFromBothPieces(bool recordedDeath)
        {
            bool suppressed = KspStatePatcher.SuppressUnityCallsForTesting;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            LedgerOrchestrator.ResetForTesting();
            try
            {
                Recording c1 = Build("cap1", 0, Lko(3000));
                Terminal(c1, 3000);
                c1.OrbitSegments.Add(new OrbitSegment
                {
                    startUT = 3000, endUT = 5000, bodyName = "Kerbin", semiMajorAxis = 600000, eccentricity = 0.1,
                    meanAnomalyAtEpoch = 1.0, epoch = 3000, isPredicted = true,
                });
                c1.ExplicitEndUT = 5000;
                c1.TerminalStateValue = TerminalState.Destroyed;
                c1.TerminalPredicted = true;
                c1.GhostVisualSnapshot = recordedDeath ? SwpTwoSeatSnapshot(true) : CrewSnapshot(SwpJeb);
                if (recordedDeath)
                {
                    c1.VesselSnapshot = SwpTwoSeatSnapshot(false);
                    c1.PartEvents.Add(new PartEvent
                    {
                        ut = 1500, partPersistentId = SwpBillSeat, eventType = PartEventType.Destroyed, partName = "cabin",
                    });
                    var loss = new GameStateEvent
                    {
                        ut = 1500, eventType = GameStateEventType.ReputationChanged,
                        key = KerbalDeathRepPenalty.VesselLossEventKey, valueBefore = 0.0, valueAfter = -10.0,
                        recordingId = "cap1",
                    };
                    GameStateStore.AddEvent(ref loss);
                }
                var tree = new RecordingTree { Id = "tp-cap", TreeName = "cap", RootRecordingId = "cap1", ActiveRecordingId = "cap1" };
                tree.AddOrReplaceRecording(c1);
                CommitThroughTheRealPath(tree);
                CommittedListOptimizer.RunOptimizationPass();
                LedgerOrchestrator.NotifyLedgerTreeCommitted(Stored(tree.Id));
                Recording oldTip = Stored(tree.Id).Recordings.Values.Single();
                Assert.All(SwpCrewRows(GameActionType.KerbalAssignment, oldTip.RecordingId),
                    a => Assert.Equal(KerbalEndState.Dead, a.KerbalEndStateField));
                Assert.Equal(recordedDeath ? 1 : 0, SwpCrewRows(GameActionType.ReputationPenalty, oldTip.RecordingId).Count);

                RecordingTree live = LiveCopy(Stored(tree.Id));
                Recording liveTip = live.Recordings[oldTip.RecordingId];
                liveTip.GhostVisualSnapshot = CrewSnapshot(SwpJeb);
                Assert.True(PredictedEndingTakeover.DropPredictedEndingForTakeover(liveTip, 3000, "v4 crewed cell").Dropped);
                FlyOn(liveTip, Build("cap-later", 3000, Burn(30), Rails(2000, "Kerbin", 900000, 0.05)));
                Terminal(liveTip, liveTip.EndUT);
                liveTip.VesselSnapshot = CrewSnapshot(SwpJeb);
                Assert.True(TreeCommitService.CommitTree(live));
                LedgerOrchestrator.NotifyLedgerTreeCommitted(Stored(tree.Id));

                RecordingTree after = Stored(tree.Id);
                output.WriteLine(RowsWithFlags(after));
                Assert.True(after.Recordings.Count >= 2, "the later flight is appended as a chain piece");
                Assert.Same(oldTip, after.Recordings[oldTip.RecordingId]);
                Assert.DoesNotContain(Ledger.Actions, a => a.Type == GameActionType.KerbalAssignment
                    && a.KerbalName == SwpJeb && a.KerbalEndStateField == KerbalEndState.Dead);
                List<GameAction> penalties = Ledger.Actions.Where(a => a.Type == GameActionType.ReputationPenalty
                    && a.RepPenaltySource == ReputationPenaltySource.KerbalDeath).ToList();
                Assert.Equal(recordedDeath ? 1 : 0, penalties.Count);
                Assert.All(penalties, a => Assert.Equal(oldTip.RecordingId, a.RecordingId));
                if (recordedDeath)
                {
                    GameAction bill = Ledger.Actions.Single(a => a.Type == GameActionType.KerbalAssignment
                        && a.KerbalName == SwpBill);
                    Assert.Equal(oldTip.RecordingId, bill.RecordingId);
                    Assert.Equal(KerbalEndState.Dead, bill.KerbalEndStateField);
                    KerbalsModule.PopulateCrewEndStates(oldTip, after);
                    Assert.Equal(KerbalEndState.Dead, oldTip.CrewEndStates[SwpBill]);
                }
                Recording newTip = after.Recordings.Values.OrderBy(r => r.ChainIndex).Last();
                Assert.NotSame(oldTip, newTip);
                Assert.Equal(KerbalEndState.Aboard, SwpCrewRows(GameActionType.KerbalAssignment, newTip.RecordingId)
                    .Single(a => a.KerbalName == SwpJeb).KerbalEndStateField);
                Assert.Contains(logLines, l => l.Contains("[LedgerOrchestrator]")
                    && l.Contains("predicted ending of kept recording='" + oldTip.RecordingId + "' taken over"));
            }
            finally
            {
                LedgerOrchestrator.ResetForTesting();
                KspStatePatcher.ResetForTesting();
                KspStatePatcher.SuppressUnityCallsForTesting = suppressed;
            }
        }

        /// <summary>A chain piece of the transfer cell: version 4, chain "tr", Jeb's start seat the
        /// cabin (the split copies the start snapshot to every later piece).</summary>
        private static Recording SwpTransferPiece(string id, int index, double start, double end)
        {
            Recording r = Build(id, start, Lko(end - start));
            r.SplitRuleVersion = SplitRuleV4.Version;
            r.ChainId = "tr";
            r.ChainIndex = index;
            r.TreeId = "tp-tr";
            var ghost = new ConfigNode("VESSEL");
            ConfigNode pod = ghost.AddNode("PART");
            pod.AddValue("persistentId", "100000");
            ConfigNode cabin = ghost.AddNode("PART");
            cabin.AddValue("persistentId", SwpBillSeat.ToString(System.Globalization.CultureInfo.InvariantCulture));
            cabin.AddValue("crew", SwpJeb);
            r.GhostVisualSnapshot = ghost;
            return r;
        }

        // Review 3 of PR 3385: an ordinary version-4 chain the optimizer cut is a linked old tip at
        // every middle piece, and a cut moves the end snapshot to the later half, so a middle has
        // none. Jeb starts in the cabin, moves to the pod inside the ship, and the empty cabin is
        // destroyed: in middle A (his start seat), and again in middle B whose copied start snapshot
        // still seats him in the cabin. Neither middle carries a death; the tip has him aboard.
        // catches: a living kerbal read Dead on a chain middle (the recorded-death read run for every
        // linked old tip, or a destroyed start seat taken for his seat with no end snapshot to say
        // where he sat), with a death respawn stamp to match.
        [Fact]
        public void ChainMiddles_SeatTransferThenTheEmptyCabinDestroyed_NoDeath()
        {
            Recording a = SwpTransferPiece("tr-a", 0, 0, 1000);
            a.PartEvents.Add(new PartEvent { ut = 600, partPersistentId = SwpBillSeat, eventType = PartEventType.Destroyed, partName = "cabin" });
            Recording b = SwpTransferPiece("tr-b", 1, 1000, 2000);
            b.PartEvents.Add(new PartEvent { ut = 1500, partPersistentId = SwpBillSeat, eventType = PartEventType.Destroyed, partName = "cabin" });
            Recording c = SwpTransferPiece("tr-c", 2, 2000, 3000);
            c.VesselSnapshot = CrewSnapshot(SwpJeb);
            Orbiting(c, 680000, 0.006);
            var tree = new RecordingTree { Id = "tp-tr", TreeName = "tr", RootRecordingId = "tr-a" };
            tree.AddOrReplaceRecording(a);
            tree.AddOrReplaceRecording(b);
            tree.AddOrReplaceRecording(c);
            Assert.True(SplitRuleV4.IsLinkedOldTip(a, tree.Recordings.Values));
            Assert.True(SplitRuleV4.IsLinkedOldTip(b, tree.Recordings.Values));

            foreach (Recording middle in new[] { a, b })
            {
                Assert.False(KerbalsModule.IsTakenOverPredictedEnding(middle));
                Assert.Empty(KerbalsModule.CollectRecordedCrewDeaths(middle, tree));
                KerbalsModule.PopulateCrewEndStates(middle, tree);
                Assert.NotEqual(KerbalEndState.Dead, middle.CrewEndStates[SwpJeb]);
                Assert.False(middle.CrewDeathRespawns.HasValue);
            }
            KerbalsModule.PopulateCrewEndStates(c, tree);
            Assert.Equal(KerbalEndState.Aboard, c.CrewEndStates[SwpJeb]);
        }

        // Review 3, the stand-in: Zed sits in Bill's seat as his stand-in and is lost before the seam
        // (gone from the end snapshot), so his Dead row names Zed while the recorded deaths name the
        // slot owner Bill. His row stays; Jeb's forecast death goes.
        // catches: the stand-in's real death retired because the row's name is not the slot owner's.
        [Fact]
        public void ClearLinkedOldTipCrewAnswer_StandInRecordedDeath_KeepsHisRow()
        {
            bool suppressed = KspStatePatcher.SuppressUnityCallsForTesting;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            CrewReservationManager.SeedReplacementForTesting(SwpBill, "Zed Kerman");
            try
            {
                var rec = new Recording { RecordingId = "si" };
                rec.TerminalStateValue = TerminalState.Destroyed;
                rec.TerminalPredicted = true;
                var ghost = new ConfigNode("VESSEL");
                ConfigNode pod = ghost.AddNode("PART");
                pod.AddValue("persistentId", "100000");
                pod.AddValue("crew", SwpJeb);
                ConfigNode cabin = ghost.AddNode("PART");
                cabin.AddValue("persistentId", SwpBillSeat.ToString(System.Globalization.CultureInfo.InvariantCulture));
                cabin.AddValue("crew", "Zed Kerman");
                rec.GhostVisualSnapshot = ghost;
                rec.VesselSnapshot = CrewSnapshot(SwpJeb);
                Ledger.AddAction(new GameAction
                {
                    UT = 10, Type = GameActionType.KerbalAssignment, RecordingId = "si", KerbalName = SwpJeb,
                    KerbalEndStateField = KerbalEndState.Dead,
                });
                Ledger.AddAction(new GameAction
                {
                    UT = 10, Type = GameActionType.KerbalAssignment, RecordingId = "si", KerbalName = "Zed Kerman",
                    KerbalEndStateField = KerbalEndState.Dead,
                });

                TreeCommitService.ClearLinkedOldTipCrewAnswer(rec, null, true, "cell");

                GameAction kept = SwpCrewRows(GameActionType.KerbalAssignment, "si").Single();
                Assert.Equal("Zed Kerman", kept.KerbalName);
                Assert.Contains(logLines, l => l.Contains("[LedgerOrchestrator]")
                    && l.Contains("retired 1 crew assignment row(s) (1 Dead); kept 1 recorded death row(s)"));
            }
            finally
            {
                CrewReservationManager.ResetReplacementsForTesting();
                KspStatePatcher.SuppressUnityCallsForTesting = suppressed;
            }
        }

        // The clear itself (review 2): only a dropped predicted ending changes anything. Then the
        // assignment row that ending decided goes, the kerbal-death penalty stays (a real stock loss),
        // the crew answer is cleared and the death respawn stamp goes with the retired deaths. Without
        // a dropped predicted ending (a confirmed crash over a remnant a later flight extends, a
        // predicted ending the link did not drop) nothing changes: the stamp stays with the deaths
        // that stand.
        // catches: crew rows retired for a confirmed ending a later flight extends (owner rule: never
        // change past ledger behavior), a real penalty retired, the stamp left after a taken-over
        // crash, or the stamp of a standing death cleared (the death made permanent).
        [Theory]
        [InlineData(true, true, false, true)]
        [InlineData(true, false, false, false)]
        [InlineData(false, true, false, false)]
        [InlineData(false, false, true, false)]
        public void ClearLinkedOldTipCrewAnswer_Decides(bool predictedTerminal, bool partDropped, bool remnant, bool retires)
        {
            bool suppressed = KspStatePatcher.SuppressUnityCallsForTesting;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            try
            {
                var rec = new Recording { RecordingId = "tip" };
                rec.TerminalStateValue = TerminalState.Destroyed;
                rec.TerminalPredicted = predictedTerminal;
                rec.TerminalRemnantSurvives = remnant;
                rec.GhostVisualSnapshot = CrewSnapshot(SwpJeb);
                rec.CrewEndStates = new Dictionary<string, KerbalEndState> { { SwpJeb, KerbalEndState.Dead } };
                rec.CrewEndStatesResolved = true;
                rec.CrewDeathRespawns = false;
                Ledger.AddAction(new GameAction
                {
                    UT = 10, Type = GameActionType.KerbalAssignment, RecordingId = "tip", KerbalName = SwpJeb,
                    KerbalEndStateField = KerbalEndState.Dead,
                });
                Ledger.AddAction(new GameAction
                {
                    UT = 10, Type = GameActionType.ReputationPenalty, RecordingId = "tip",
                    RepPenaltySource = ReputationPenaltySource.KerbalDeath,
                });
                Ledger.AddAction(new GameAction { UT = 10, Type = GameActionType.KerbalAssignment, RecordingId = "other", KerbalName = SwpJeb });

                Assert.Equal(retires, TreeCommitService.ClearLinkedOldTipCrewAnswer(rec, null, partDropped, "cell"));

                Assert.Equal(retires, rec.CrewEndStates == null);
                Assert.Equal(!retires, rec.CrewEndStatesResolved);
                Assert.Equal(!retires, rec.CrewDeathRespawns.HasValue);
                Assert.Equal(retires ? 0 : 1, SwpCrewRows(GameActionType.KerbalAssignment, "tip").Count);
                Assert.Single(SwpCrewRows(GameActionType.ReputationPenalty, "tip"));
                Assert.Single(SwpCrewRows(GameActionType.KerbalAssignment, "other"));
            }
            finally
            {
                KspStatePatcher.SuppressUnityCallsForTesting = suppressed;
            }
        }

        // Review 2, the chain append's link on a row with no predicted ending: a confirmed crash over a
        // surviving remnant (owner ruling Q6b) a later flight extends. The link clears the crew answer
        // as every link does (a chain middle's read), and nothing else: the Dead row and the death
        // respawn stamp stay with the death that stands.
        // catches: the respawn stamp cleared by the link while the real Dead row stays (the next
        // population finds no death to stamp, and the death becomes permanent though stock respawns him).
        [Fact]
        public void ApplyLaterFlightLinks_ConfirmedRemnantCrash_KeepsTheRespawnStampAndTheDeath()
        {
            bool suppressed = KspStatePatcher.SuppressUnityCallsForTesting;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            try
            {
                var rec = new Recording { RecordingId = "rem" };
                rec.TerminalStateValue = TerminalState.Destroyed;
                rec.TerminalRemnantSurvives = true;
                rec.CrewEndStates = new Dictionary<string, KerbalEndState> { { SwpJeb, KerbalEndState.Dead } };
                rec.CrewEndStatesResolved = true;
                rec.CrewDeathRespawns = true;
                rec.CrewDeathRespawnSeconds = 3600;
                Ledger.AddAction(new GameAction
                {
                    UT = 10, Type = GameActionType.KerbalAssignment, RecordingId = "rem", KerbalName = SwpJeb,
                    KerbalEndStateField = KerbalEndState.Dead,
                });
                var piece = new Recording { RecordingId = "rem-later" };
                TreeCommitService.ApplyLaterFlightLinks(new List<TreeCommitService.LaterFlightLink>
                {
                    new TreeCommitService.LaterFlightLink { OldTip = rec, Piece = piece, CommitEnd = 100, ChainIdForUnchainedOldTip = "ch" },
                }, "t-rem");

                Assert.Null(rec.CrewEndStates);
                Assert.True(rec.CrewDeathRespawns.HasValue && rec.CrewDeathRespawns.Value);
                Assert.Equal(3600, rec.CrewDeathRespawnSeconds);
                Assert.Equal(KerbalEndState.Dead, SwpCrewRows(GameActionType.KerbalAssignment, "rem").Single().KerbalEndStateField);
            }
            finally
            {
                KspStatePatcher.SuppressUnityCallsForTesting = suppressed;
            }
        }

        // A link to another ship (a staging, a kerbal) is no takeover: the row's own predicted ending
        // is its ship's ending and stays.
        // catches: the drop keyed on any link instead of a child that flies the ship on.
        [Theory]
        [InlineData(BranchPointType.JointBreak)]
        [InlineData(BranchPointType.Undock)]
        [InlineData(BranchPointType.EVA)]
        public void SwitchLinkPredicted_LinkToAnotherShip_KeepsThePredictedEnding(BranchPointType type)
        {
            CommitThroughTheRealPath(SwTree("tsw", "ship", SwpRowWithPredictedTail("ship")));
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree live = LiveCopy(Stored("tsw"));
            Recording child = SwRow("child", SwProbePid, SwProbeGuid, 1500, 300);
            child.ParentBranchPointId = "bp-x";
            live.AddOrReplaceRecording(child);
            live.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-x", UT = 1500, Type = type,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string> { "child" },
            });
            live.Recordings["ship"].ChildBranchPointId = "bp-x";

            Assert.True(TreeCommitService.CommitTree(live));

            Recording ship = Stored("tsw").Recordings["ship"];
            Assert.Equal("bp-x", ship.ChildBranchPointId);
            Assert.Equal(SwpTailEnd, ship.EndUT, 3);
            Assert.Contains(ship.OrbitSegments, s => s.isPredicted && s.endUT == SwpTailEnd);
            Assert.Contains(logLines, l => l.Contains("kept rec=ship keeps its predicted part")
                && l.Contains("reason=no-child-flies-the-ship-on"));
        }

        // ------------------------------------------------------------------ the pure decision

        private static RecordingTree SwpPureTree(Recording parent, Recording child, BranchPointType type, double bpUT)
        {
            var t = new RecordingTree { Id = "tpure", TreeName = "tpure", RootRecordingId = parent.RecordingId };
            t.AddOrReplaceRecording(parent);
            t.AddOrReplaceRecording(child);
            parent.ChildBranchPointId = "bp-p";
            child.ParentBranchPointId = "bp-p";
            t.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-p", UT = bpUT, Type = type,
                ParentRecordingIds = new List<string> { parent.RecordingId },
                ChildRecordingIds = new List<string> { child.RecordingId },
            });
            return t;
        }

        // catches: the drop cut anywhere but the row's last flown instant, or applied to a row whose
        // continuation starts after its end (the replay reached the ending; the live take-over after
        // the end keeps such a tail as recorded history).
        [Theory]
        [InlineData(BranchPointType.VesselSwitchContinuation, SwTransportPid, 1500.0, true, null)]
        [InlineData(BranchPointType.Dock, SwTransportPid, 1500.0, true, null)]
        [InlineData(BranchPointType.Dock, SwProbePid, 1500.0, false, "no-child-flies-the-ship-on")]
        [InlineData(BranchPointType.VesselSwitchContinuation, SwProbePid, 1500.0, true, null)]
        [InlineData(BranchPointType.VesselSwitchContinuation, SwTransportPid, SwpTailEnd, false, "continuation-starts-at-or-after-the-end")]
        [InlineData(BranchPointType.VesselSwitchContinuation, SwTransportPid, SwpTailEnd + 100, false, "continuation-starts-at-or-after-the-end")]
        public void DropPredictedPartPastContinuation_Decides(BranchPointType type, uint childPid, double bpUT,
            bool dropped, string keepReason)
        {
            Recording parent = SwpRowWithPredictedTail("par");
            Recording child = SwRow("kid", childPid, SwProbeGuid, bpUT, 300);
            RecordingTree t = SwpPureTree(parent, child, type, bpUT);

            string result = TreeCommitService.DropPredictedPartPastContinuation(t, t.BranchPoints[0], parent);

            Assert.Equal(dropped, result != null);
            if (dropped)
                AssertEndsAtItsLastFlownSample(parent, 1000);
            else
            {
                Assert.Equal(SwpTailEnd, parent.EndUT, 3);
                Assert.Contains(logLines, l => l.Contains("kept rec=par keeps its predicted part") && l.Contains("reason=" + keepReason));
            }
        }

        // catches: a log line or a write on the common row that has no predicted part.
        [Fact]
        public void DropPredictedPartPastContinuation_NoPredictedPart_DoesNothingQuietly()
        {
            Recording parent = SwRow("par", SwTransportPid, SwTransportGuid, 0, 1000);
            RecordingTree t = SwpPureTree(parent, SwRow("kid", SwTransportPid, SwTransportGuid, 1500, 300),
                BranchPointType.VesselSwitchContinuation, 1500);
            parent.FilesDirty = false;
            logLines.Clear();

            Assert.Null(TreeCommitService.DropPredictedPartPastContinuation(t, t.BranchPoints[0], parent));

            Assert.False(parent.FilesDirty);
            Assert.Equal(1000, parent.EndUT, 3);
            Assert.DoesNotContain(logLines, l => l.Contains("predicted part"));
        }
    }
}
