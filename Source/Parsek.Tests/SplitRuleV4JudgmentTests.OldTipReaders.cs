using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Build step 4 of split rule version 4, the 5.4 reader audit (docs/dev/design-split-rule-v4.md,
    /// "5.4 reader audit"): one cell per reader that read a linked old tip's kept terminal fields
    /// as the chain's ending. Each cell runs the reader twice on the appended shape (an old tip
    /// that kept its terminal, a later piece of its chain after it): once with both rows at
    /// version 4, where the reader now answers as for a chain middle, and once with the same rows
    /// at version 3, where its answer is the version 1 to 3 one, unchanged.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        private const string OldTipGuid = "0123456789abcdef0123456789abcdef";
        private const uint OldTipPid = 4242u;

        /// <summary>
        /// The appended shape: "ot1" (the old tip, StartUT 0, EndUT 1000, ending
        /// <paramref name="oldEnd"/>) and "ot2" (the next piece of chain "ot", 1000 to 2000,
        /// Orbiting, or no terminal when <paramref name="tipTerminated"/> is false: a tip committed
        /// in flight), one launch, both at <paramref name="version"/>, registered in the store.
        /// </summary>
        private static RecordingTree OldTipShape(
            int version, TerminalState oldEnd, bool oldPredicted, bool tipTerminated = true,
            bool tipPredictedDestroyed = false)
        {
            var tree = new RecordingTree { Id = "tp-ot-v" + version, TreeName = "ot", RootRecordingId = "ot1" };
            foreach (var (id, start, index) in new[] { ("ot1", 0.0, 0), ("ot2", 1000.0, 1) })
            {
                Recording r = Build(id, start, Lko(1000));
                r.TreeId = tree.Id;
                r.SplitRuleVersion = version;
                r.ChainId = "ot";
                r.ChainIndex = index;
                Terminal(r, start + 1000);
                r.VesselSnapshot = CrewSnapshot("Bill Kerman");
                r.RecordedVesselGuid = OldTipGuid;
                r.VesselPersistentId = OldTipPid;
                r.VesselName = "Linked";
                tree.AddOrReplaceRecording(r);
            }
            Recording old = tree.Recordings["ot1"], tip = tree.Recordings["ot2"];
            old.TerminalStateValue = oldEnd;
            old.TerminalPredicted = oldPredicted;
            if (!tipTerminated)
                tip.TerminalStateValue = null;
            if (tipPredictedDestroyed)
            {
                tip.TerminalStateValue = TerminalState.Destroyed;
                tip.TerminalPredicted = true;
            }
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording r in tree.Recordings.Values.OrderBy(r => r.StartUT).ToList())
                RecordingStore.AddRecordingWithTreeForTesting(r);
            return tree;
        }

        private void ResetStore() => OptimizerRepeatPassSweepTests.Reset();

        // Design 5.4 audit, flight engine past-end path (GhostPlaybackEngine.HandlePastEndGhost):
        // the host flags a linked old tip, and the past end then plays no explosion or quiet end
        // and the end splash reads no Destroyed ending; the version-3 row is not flagged.
        // catches: an old tip whose predicted crash the later flight dropped exploding at the
        // commit end while its chain flies on.
        [Fact]
        public void OldTipReader_EnginePastEnd_PlaysNoEndingAtTheSeam()
        {
            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Destroyed, true);
            Recording old = v4.Recordings["ot1"];
            Assert.True(RecordingChainQueries.IsLinkedOldTip(old));
            Assert.False(RecordingChainQueries.IsLinkedOldTip(v4.Recordings["ot2"]));
            var flags = new TrajectoryPlaybackFlags { isMidChain = true, endIsLinkedOldTip = true };
            Assert.False(GhostPlaybackEngine.ShouldPlayEndingEffectsAtPastEnd(flags));
            Assert.True(GhostPlaybackEngine.ShouldPlayEndingEffectsAtPastEnd(new TrajectoryPlaybackFlags { isMidChain = true }));
            Assert.False(GhostPlaybackEngine.IsDestroyedEndForSplash(GhostSplashTrigger.End, old, endIsChainSeam: true));
            Assert.True(GhostPlaybackEngine.IsDestroyedEndForSplash(GhostSplashTrigger.End, old, endIsChainSeam: false));

            ResetStore();
            RecordingTree v3 = OldTipShape(3, TerminalState.Destroyed, true);
            Assert.False(RecordingChainQueries.IsLinkedOldTip(v3.Recordings["ot1"]));
        }

        // Design 5.4 audit, KSC ghost end (ParsekKSC.TriggerExplosionIfDestroyed): a linked old
        // tip's Destroyed plays no explosion at its seam; a version-3 row is unchanged.
        // catches: the KSC twin of the flight past-end explosion.
        [Fact]
        public void OldTipReader_KscEnd_PlaysNoEndingAtTheSeam()
        {
            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Destroyed, true);
            Assert.True(ParsekKSC.IsLinkedOldTipEnd(v4.Recordings["ot1"]));
            Assert.False(ParsekKSC.IsLinkedOldTipEnd(v4.Recordings["ot2"]));
            ResetStore();
            RecordingTree v3 = OldTipShape(3, TerminalState.Destroyed, true);
            Assert.False(ParsekKSC.IsLinkedOldTipEnd(v3.Recordings["ot1"]));
        }

        // Design 5.4 audit, PredictedEndingRecovery.SelectRecoveryTargets: a stock recovery of the
        // launch leaves a linked old tip's kept predicted crash as committed (Info, reason
        // linked-old-tip); the version-3 row is a Recover target as before.
        // catches: the recovery converting the old tip to Recovered, ending its line at the seam.
        [Fact]
        public void OldTipReader_PredictedEndingRecovery_LeavesTheOldTip()
        {
            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Destroyed, true);
            List<Recording> targets = PredictedEndingRecovery.SelectRecoveryTargets(
                RecordingStore.CommittedRecordings, OldTipGuid, 2500, null, "cell");
            Assert.DoesNotContain(targets, r => r.RecordingId == "ot1");
            Assert.Contains(logLines, l => l.Contains("rec=ot1") && l.Contains("reason=linked-old-tip"));

            ResetStore();
            OldTipShape(3, TerminalState.Destroyed, true);
            targets = PredictedEndingRecovery.SelectRecoveryTargets(
                RecordingStore.CommittedRecordings, OldTipGuid, 2500, null, "cell");
            Assert.Contains(targets, r => r.RecordingId == "ot1");
        }

        // Design 5.4 audit, PredictedCrashReconciler.EvaluatePass: a linked old tip's kept
        // predicted crash is no candidate (linkedOldTips counter, in the pass summary); the
        // version-3 row is a candidate whose vessel is gone.
        // catches: the reconciler rewriting the committed old tip as contradicted or deleted.
        [Fact]
        public void OldTipReader_PredictedCrashReconciler_SkipsTheOldTip()
        {
            Func<Recording, PredictedCrashLiveFacts> gone = r => default(PredictedCrashLiveFacts);
            OldTipShape(SplitRuleV4.Version, TerminalState.Destroyed, true);
            PredictedCrashReconcilePassResult pass = PredictedCrashReconciler.EvaluatePass(
                RecordingStore.CommittedRecordings, null, gone, 5000, true, 0, new Dictionary<string, double>());
            Assert.Equal(0, pass.Candidates);
            Assert.Equal(1, pass.LinkedOldTips);
            Assert.Empty(pass.Gone);
            Assert.Contains("linkedOldTips=1", PredictedCrashReconciler.FormatPassSummary(pass, "FLIGHT", 5000, 0, 0));

            ResetStore();
            OldTipShape(3, TerminalState.Destroyed, true);
            pass = PredictedCrashReconciler.EvaluatePass(
                RecordingStore.CommittedRecordings, null, gone, 5000, true, 0, new Dictionary<string, double>());
            Assert.Equal(1, pass.Candidates);
            Assert.Contains(pass.Gone, r => r.RecordingId == "ot1");
        }

        // Design 5.4 audit, PredictedTouchdownStockFate.EvaluatePass: a linked old tip's kept
        // predicted touchdown is no candidate; the version-3 row is.
        // catches: the stock-fate pass reading the old tip's vessel (flown on) against its
        // touchdown and converting the committed row.
        [Fact]
        public void OldTipReader_PredictedTouchdownStockFate_SkipsTheOldTip()
        {
            Func<Recording, PredictedCrashLiveFacts> gone = r => default(PredictedCrashLiveFacts);
            OldTipShape(SplitRuleV4.Version, TerminalState.Landed, true);
            PredictedTouchdownPassResult pass = PredictedTouchdownStockFate.EvaluatePass(
                RecordingStore.CommittedRecordings, null, null, gone, 5000, true, 0, new Dictionary<string, double>());
            Assert.Equal(0, pass.Candidates);
            Assert.Equal(1, pass.LinkedOldTips);
            Assert.Contains("linkedOldTips=1", PredictedTouchdownStockFate.FormatPassSummary(pass, "FLIGHT", 5000, 0, 0, 0));

            ResetStore();
            OldTipShape(3, TerminalState.Landed, true);
            pass = PredictedTouchdownStockFate.EvaluatePass(
                RecordingStore.CommittedRecordings, null, null, gone, 5000, true, 0, new Dictionary<string, double>());
            Assert.Equal(1, pass.Candidates);
            Assert.Equal(0, pass.LinkedOldTips);
        }

        // Design 5.4 audit, ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn: an
        // Orbiting linked old tip keeps its snapshot but its spawn stamp moved to the tip, so no
        // map vessel is parked for it past its end; the version-3 row keeps the retention.
        // catches: a flight map vessel held past the seam for a spawn that never comes.
        [Fact]
        public void OldTipReader_TerminalRealSpawnMapRetention_RefusesTheOldTip()
        {
            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Orbiting, false);
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(v4.Recordings["ot1"], false));
            ResetStore();
            RecordingTree v3 = OldTipShape(3, TerminalState.Orbiting, false);
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(v3.Recordings["ot1"], false));
        }

        // Design 5.4 audit, GhostMapPresence.ResolveGhostProtoPresenceTerminal (TS, flight map
        // and polyline presence): a linked old tip's kept Destroyed reads as a chain middle's
        // (no terminal); the version-3 row keeps its own Destroyed, which the presence gate admits
        // since map icons step 9 (a crash ghost keeps its map vessel for its life).
        // catches: an old tip read with an ending its later flight dropped.
        [Fact]
        public void OldTipReader_MapPresenceEligibility_ReadsTheOldTipAsAMiddle()
        {
            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Destroyed, true);
            TerminalState? t4 = GhostMapPresence.ResolveGhostProtoPresenceTerminal(v4.Recordings["ot1"]);
            Assert.Null(t4);
            Assert.True(GhostMapPresence.IsTerminalStateEligibleForGhostProtoPresence(t4));
            ResetStore();
            RecordingTree v3 = OldTipShape(3, TerminalState.Destroyed, true);
            TerminalState? t3 = GhostMapPresence.ResolveGhostProtoPresenceTerminal(v3.Recordings["ot1"]);
            Assert.Equal(TerminalState.Destroyed, t3);
        }

        // Design 5.4 audit, RecordingTree.AreAllLeavesTerminal (the tree destruction merge gate):
        // a linked old tip is no line end, so an Orbiting one does not block the gate once the
        // active tip is destroyed; the version-3 row still counts as an alive leaf.
        // catches: the destruction merge gate blocked by (or, for a kept predicted crash, satisfied
        // by) a row whose line goes on in its chain.
        [Fact]
        public void OldTipReader_DestructionGate_SkipsTheOldTip()
        {
            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Orbiting, false);
            Assert.True(RecordingTree.AreAllLeavesTerminal(v4.Recordings, "ot2", true, v4.BranchPoints));
            Assert.Contains(logLines, l => l.Contains("AreAllLeavesTerminal: leaves=1") && l.Contains("linkedOldTips=1"));
            ResetStore();
            RecordingTree v3 = OldTipShape(3, TerminalState.Orbiting, false);
            Assert.False(RecordingTree.AreAllLeavesTerminal(v3.Recordings, "ot2", true, v3.BranchPoints));
        }

        // Design 5.4 audit, PredictedTakeoverLeaf.ResolveInTree (the Q1b leaf a takeover of the
        // live vessel continues from): with a kept prediction on the linked old tip and a
        // prediction on the tip, the tip is the leaf; at version 3 the two are ambiguous (null).
        // catches: a takeover continuing from the old tip, or refused as ambiguous because of it.
        [Fact]
        public void OldTipReader_PredictedTakeoverLeaf_PicksTheTip()
        {
            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Destroyed, true, tipPredictedDestroyed: true);
            Assert.Equal("ot2", PredictedTakeoverLeaf.ResolveInTree(v4, OldTipPid, OldTipGuid));
            Assert.Contains(logLines, l => l.Contains("Takeover leaf skipped") && l.Contains("rec=ot1"));
            ResetStore();
            RecordingTree v3 = OldTipShape(3, TerminalState.Destroyed, true, tipPredictedDestroyed: true);
            Assert.Null(PredictedTakeoverLeaf.ResolveInTree(v3, OldTipPid, OldTipGuid));
        }

        // Design 5.4 audit, MissionEventDigest (AddTerminalRows): no ending row at a linked old
        // tip's commit end; the version-3 row writes one there.
        // catches: the digest saying the vessel ended in orbit while its chain flies on.
        [Fact]
        public void OldTipReader_MissionEventDigest_WritesNoEndAtTheSeam()
        {
            string verb = MissionCompositionBuilder.TerminalName(TerminalState.Orbiting);
            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Orbiting, false);
            double seam = v4.Recordings["ot1"].EndUT;
            List<MissionEventRow> rows = MissionEventDigest.Build(null, v4, null, null, null);
            Assert.DoesNotContain(rows, r => r.Verb == verb && r.UT == seam);
            Assert.Contains(rows, r => r.Verb == verb && r.UT == v4.Recordings["ot2"].EndUT);
            ResetStore();
            RecordingTree v3 = OldTipShape(3, TerminalState.Orbiting, false);
            rows = MissionEventDigest.Build(null, v3, null, null, null);
            Assert.Contains(rows, r => r.Verb == verb && r.UT == seam);
        }

        // Design 5.4 audit, MissionStructureList close-out (IsCloseOut): a part action in the last
        // 0.25 s before a linked old tip's commit end is the player's, shown in the log; at
        // version 3 a Destroyed row's last moment is a close-out and the action is hidden.
        // catches: the old tip's kept predicted crash hiding the player's last actions.
        [Fact]
        public void OldTipReader_MissionLogCloseOut_KeepsTheActionAtTheSeam()
        {
            foreach (int version in new[] { SplitRuleV4.Version, 3 })
            {
                ResetStore();
                RecordingTree tree = OldTipShape(version, TerminalState.Destroyed, true);
                Recording old = tree.Recordings["ot1"];
                old.PartEvents.Add(new PartEvent
                {
                    ut = old.EndUT - 0.1, eventType = PartEventType.LightOn, partPersistentId = 100000, partName = "light",
                });
                List<StructureStep> steps = MissionStructureListBuilder.Build(tree, MissionStructureBuilder.Build(tree));
                bool shown = steps.Any(s => (s.Label ?? "").Contains("Lights on"));
                output.WriteLine($"v{version}: lights-on step shown={shown}");
                Assert.Equal(version == SplitRuleV4.Version, shown);
            }
        }

        // Design 5.4 audit, TimelineRowHover.ResolveLaunchEnd: with the tip committed in flight
        // (no terminal), the launch line ends at the tip, not at the linked old tip's kept
        // ending; at version 3 the terminated row wins as before.
        // catches: the timeline hover telling the old tip's commit-time ending.
        [Fact]
        public void OldTipReader_TimelineLaunchEnd_EndsAtTheTip()
        {
            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Orbiting, false, tipTerminated: false);
            Assert.Same(v4.Recordings["ot2"],
                TimelineRowHover.ResolveLaunchEnd(v4.Recordings["ot1"], RecordingStore.CommittedRecordings));
            ResetStore();
            RecordingTree v3 = OldTipShape(3, TerminalState.Orbiting, false, tipTerminated: false);
            Assert.Same(v3.Recordings["ot1"],
                TimelineRowHover.ResolveLaunchEnd(v3.Recordings["ot1"], RecordingStore.CommittedRecordings));
        }

        // Design 5.4 audit, RecordingsTableUI.GetGroupStatus: with the tip committed in flight, a
        // past group's status word is not the linked old tip's kept ending ("past"); at version 3
        // the terminated row's ending is the word as before.
        // catches: a group reading "Orbiting" or "Destroyed" from a row whose chain goes on.
        [Fact]
        public void OldTipReader_GroupStatus_IgnoresTheOldTipEnding()
        {
            OldTipShape(SplitRuleV4.Version, TerminalState.Orbiting, false, tipTerminated: false);
            var all = new HashSet<int> { 0, 1 };
            RecordingsTableUI.GetGroupStatus(all, RecordingStore.CommittedRecordings, 5000, out string text4, out int order4);
            Assert.Equal("past", text4);
            Assert.Equal(2, order4);
            ResetStore();
            OldTipShape(3, TerminalState.Orbiting, false, tipTerminated: false);
            RecordingsTableUI.GetGroupStatus(all, RecordingStore.CommittedRecordings, 5000, out string text3, out _);
            Assert.Equal("Orbiting", text3);
        }

        // Design 5.4 audit, the Recordings table row (ResolveRecordingStatusText, GetStatusOrder,
        // FormatEndPosition): a predicted crash or touchdown the ship flew on from is no ending of
        // the row; one that was flown (in orbit) still is; a version-3 row is unchanged.
        // catches: a depot's older row reading "Destroyed, Kerbin" while the depot flies on.
        [Theory]
        [InlineData(TerminalState.Destroyed, true, false)]
        [InlineData(TerminalState.Landed, true, false)]
        [InlineData(TerminalState.Orbiting, false, true)]
        public void OldTipReader_TableRow_ShowsNoEndingTheShipFlewPast(TerminalState end, bool predicted, bool shown)
        {
            Recording old = OldTipShape(3, end, predicted).Recordings["ot1"];
            string endPlace = RecordingsTableUI.FormatEndPosition(old);
            Assert.Equal(end.ToString(), RecordingsTableUI.ResolveRecordingStatusText(old, 5000, out _, out bool isEnding));
            Assert.True(isEnding);
            Assert.Equal(2, RecordingsTableUI.GetStatusOrder(old, 500));

            ResetStore();
            old = OldTipShape(SplitRuleV4.Version, end, predicted).Recordings["ot1"];
            Assert.Equal(shown ? end.ToString() : "past",
                RecordingsTableUI.ResolveRecordingStatusText(old, 5000, out int order, out isEnding));
            Assert.Equal(2, order);
            Assert.Equal(shown, isEnding);
            Assert.Equal(shown, endPlace == RecordingsTableUI.FormatEndPosition(old));
            Assert.Equal(shown ? 2 : 1, RecordingsTableUI.GetStatusOrder(old, 500));

            // The Tracking Station popup of a click on its marker.
            try
            {
                GhostTrackingStationSelection.SelectRecordingMarker(0, old, "test");
                TrackingStationGhostSelectionInfo clicked = GhostTrackingStationSelection.SelectedGhost;
                string popup = ParsekTrackingStation.BuildGhostPopupText(clicked, 500);
                Assert.Equal(shown, popup.Contains("\nEnd state: " + end));
                Assert.Equal(shown, popup.Contains("End state"));
                Assert.EndsWith("\nLost on the way: Probe 3",
                    ParsekTrackingStation.BuildGhostPopupText(clicked, 500, false, "Lost on the way: Probe 3"));
            }
            finally
            {
                GhostTrackingStationSelection.ClearSelectedGhost("test");
            }
        }

        // Design 5.4 audit, ParsekScenario.IsTerminalEventTarget (the pending-tree recovery /
        // destruction stamp, the in-flight Recover request and the recovery owner pick): a linked
        // old tip is no target, its chain's later piece is; at version 3 the row is a target.
        // catches: a recovery stamping the old tip Recovered (end stretched, snapshot dropped,
        // recovery funds paired twice) beside the tip, or the owner pick seeing two targets.
        [Fact]
        public void OldTipReader_TerminalEventTarget_IsTheTipNotTheOldTip()
        {
            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Orbiting, false);
            Assert.False(ParsekScenario.IsTerminalEventTarget(v4.Recordings["ot1"], v4, null));
            Assert.True(ParsekScenario.IsTerminalEventTarget(v4.Recordings["ot2"], v4, null));
            ResetStore();
            RecordingTree v3 = OldTipShape(3, TerminalState.Orbiting, false);
            Assert.True(ParsekScenario.IsTerminalEventTarget(v3.Recordings["ot1"], v3, null));
        }

        // Design 5.4 audit, the flight engine's ending sink (GhostPlaybackEngine.TriggerExplosionIfDestroyed,
        // read by the loop cycle, the expiring copy, the early debris end and the end splash) and
        // the watched completion hold (ParsekPlaybackPolicy.WatchHoldSecondsForEnd): a row flagged
        // as a linked old tip plays no ending and gets the plain hold; unflagged (every version 1
        // to 3 row, OldTipReader_EnginePastEnd pins the flag) keeps the Destroyed hold.
        // catches: a looped or watched old tip exploding at its seam.
        [Fact]
        public void OldTipReader_EngineEndingSinkAndWatchHold_PlayNoEndingAtTheSeam()
        {
            var flags = new[]
            {
                new TrajectoryPlaybackFlags { endIsLinkedOldTip = true },
                new TrajectoryPlaybackFlags(),
            };
            Assert.True(GhostPlaybackEngine.IsLinkedOldTipEndThisFrame(flags, 0));
            Assert.False(GhostPlaybackEngine.IsLinkedOldTipEndThisFrame(flags, 1));
            Assert.False(GhostPlaybackEngine.IsLinkedOldTipEndThisFrame(null, 0));
            Assert.False(GhostPlaybackEngine.IsLinkedOldTipEndThisFrame(flags, 2));

            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Destroyed, true);
            Recording old = v4.Recordings["ot1"];
            var seam = new PlaybackCompletedEvent
            {
                Trajectory = old,
                Flags = new TrajectoryPlaybackFlags { endIsLinkedOldTip = RecordingChainQueries.IsLinkedOldTip(old) },
            };
            Assert.Equal(3f, ParsekPlaybackPolicy.WatchHoldSecondsForEnd(seam));
            ResetStore();
            RecordingTree v3 = OldTipShape(3, TerminalState.Destroyed, true);
            Recording old3 = v3.Recordings["ot1"];
            var end = new PlaybackCompletedEvent
            {
                Trajectory = old3,
                Flags = new TrajectoryPlaybackFlags { endIsLinkedOldTip = RecordingChainQueries.IsLinkedOldTip(old3) },
            };
            Assert.Equal(5f, ParsekPlaybackPolicy.WatchHoldSecondsForEnd(end));
        }

        // Design 5.4 audit, RewindInvoker.ResolveInPlaceContinuationDebrisToKill: the quicksave's
        // copy of a vessel whose linked old tip kept a predicted Destroyed (its chain flies on,
        // Orbiting) is left alone; at version 3 the Destroyed row makes it a kill.
        // catches: an in-place Re-Fly killing a live vessel whose line goes on.
        [Fact]
        public void OldTipReader_InPlaceDebrisKill_SparesTheOldTipVessel()
        {
            var marker = new ReFlySessionMarker
            {
                SessionId = "sess_oldtip",
                ActiveReFlyRecordingId = "other",
                OriginChildRecordingId = "other",
                InPlaceContinuation = true,
            };
            var leftAlone = new List<(uint, string, string)> { (OldTipPid, OldTipGuid, "Linked") };

            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Destroyed, true);
            marker.TreeId = v4.Id;
            List<uint> kill4 = RewindInvoker.ResolveInPlaceContinuationDebrisToKill(
                marker, new List<RecordingTree> { v4 }, leftAlone, null);
            Assert.Empty(kill4);

            ResetStore();
            RecordingTree v3 = OldTipShape(3, TerminalState.Destroyed, true);
            marker.TreeId = v3.Id;
            List<uint> kill3 = RewindInvoker.ResolveInPlaceContinuationDebrisToKill(
                marker, new List<RecordingTree> { v3 }, leftAlone, null);
            Assert.Contains(OldTipPid, kill3);
        }

        // Design 5.4 audit, MissionProfileLineBuilder's stage separation hover (JoinEndings): a
        // dropped piece whose first row is a linked old tip names its chain tip's ending (here
        // Destroyed); at version 3 it names the row's own (in orbit).
        // catches: the hover saying a piece stayed in orbit while its later flight crashed it.
        [Fact]
        public void OldTipReader_ProfileDebrisEnding_ReadsTheChainTip()
        {
            RecordingTree v4 = OldTipShape(SplitRuleV4.Version, TerminalState.Orbiting, false, tipPredictedDestroyed: true);
            Assert.Equal(TerminalState.Destroyed,
                MissionProfileLineBuilder.DebrisLineTerminal(v4.Recordings["ot1"], v4.Recordings));
            Assert.Equal(TerminalState.Destroyed,
                MissionProfileLineBuilder.DebrisLineTerminal(v4.Recordings["ot2"], v4.Recordings));
            ResetStore();
            RecordingTree v3 = OldTipShape(3, TerminalState.Orbiting, false, tipPredictedDestroyed: true);
            Assert.Equal(TerminalState.Orbiting,
                MissionProfileLineBuilder.DebrisLineTerminal(v3.Recordings["ot1"], v3.Recordings));
        }
    }
}
