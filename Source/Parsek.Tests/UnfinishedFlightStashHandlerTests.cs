using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class UnfinishedFlightStashHandlerTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorParsekLogSuppress;
        private readonly bool priorStoreSuppress;

        public UnfinishedFlightStashHandlerTests()
        {
            priorParsekLogSuppress = ParsekLog.SuppressLogging;
            priorStoreSuppress = RecordingStore.SuppressLogging;

            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.SuppressLogging = true;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RewindPointReaper.ResetTestOverrides();
            UnfinishedFlightStashHandler.ResetForTesting();
            UnfinishedFlightStashHandler.UtcNowForTesting =
                () => new DateTime(2026, 4, 29, 8, 9, 10, DateTimeKind.Utc);
        }

        public void Dispose()
        {
            UnfinishedFlightStashHandler.ResetForTesting();
            RewindPointReaper.ResetTestOverrides();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = priorParsekLogSuppress;
            RecordingStore.SuppressLogging = priorStoreSuppress;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        private static Recording Rec(
            string id,
            TerminalState terminal,
            MergeState state = MergeState.Immutable)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = id,
                TreeId = "tree_1",
                MergeState = state,
                ParentBranchPointId = "bp_1",
                TerminalStateValue = terminal,
            };
        }

        private static ChildSlot Slot(int index, string origin)
        {
            return new ChildSlot
            {
                SlotIndex = index,
                OriginChildRecordingId = origin,
                Controllable = true,
            };
        }

        private static ParsekScenario InstallScenario(RewindPoint rp)
        {
            var scenario = new ParsekScenario
            {
                RewindPoints = new List<RewindPoint> { rp },
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
            return scenario;
        }

        private static GameAction RecordingScopedAction(
            GameActionType type,
            string recordingId,
            string actionId)
        {
            return new GameAction
            {
                ActionId = actionId,
                Type = type,
                RecordingId = recordingId,
                UT = 12.0,
                SubjectId = "crewReport@MunSrfLanded",
                ScienceAwarded = 1.5f,
                NodeId = "survivability",
                Cost = 5.0f,
            };
        }

        [Fact]
        public void TryStash_SetsStashBit_DemotesTipToCommittedProvisional_LogsAndBlocksReap()
        {
            // Stash sets the monotonic Stashed bit AND opens the slot by
            // demoting its effective tip from Immutable to CommittedProvisional
            // (open/closed is read from the tip MergeState after
            // collapse-seal-into-mergestate).
            var landed = Rec("rec_landed", TerminalState.Landed);
            var focus = Rec("rec_focus", TerminalState.Orbiting);
            RecordingStore.AddRecordingWithTreeForTesting(focus, "tree_1");
            RecordingStore.AddRecordingWithTreeForTesting(landed, "tree_1");
            var rp = new RewindPoint
            {
                RewindPointId = "rp_1",
                BranchPointId = "bp_1",
                FocusSlotIndex = 0,
                SessionProvisional = false,
                ChildSlots = new List<ChildSlot>
                {
                    Slot(0, "rec_focus"),
                    Slot(1, "rec_landed")
                }
            };
            var scenario = InstallScenario(rp);
            int versionBefore = scenario.SupersedeStateVersion;

            bool ok = UnfinishedFlightStashHandler.TryStash(landed, out string reason);

            Assert.True(ok);
            Assert.Null(reason);
            Assert.True(rp.ChildSlots[1].Stashed);
            Assert.Equal("2026-04-29T08:09:10.0000000Z", rp.ChildSlots[1].StashedRealTime);
            Assert.Equal(MergeState.CommittedProvisional, landed.MergeState);
            Assert.NotEqual(versionBefore, scenario.SupersedeStateVersion);
            Assert.True(EffectiveState.IsUnfinishedFlight(landed));
            Assert.False(RewindPointReaper.IsReapEligible(rp, scenario.RecordingSupersedes));
            Assert.Contains(logLines, l =>
                l.Contains("[UnfinishedFlights]")
                && l.Contains("Stashed slot=1")
                && l.Contains("rec=rec_landed")
                && l.Contains("tipDemoted=True")
                && l.Contains("reaperBlocked=True"));
        }

        // The owner's mission of 2026-12-26 (todo SEAL-ON-A-LANDED-SHIP-DOES-NOTHING): a launch the
        // optimizer cut in two, so the slot's origin has no branch link and no ending of its own,
        // beside a dropped stage whose open slot keeps the rewind point.
        private static ParsekScenario InstallCutLaunch(
            out Recording head, out Recording tip, out Recording stage, out RewindPoint rp)
        {
            head = Rec("rec_head", TerminalState.Landed);
            head.ParentBranchPointId = null;
            head.TerminalStateValue = null;
            head.ChainId = "chain_1";
            head.ChainIndex = 0;
            head.RewindSaveFileName = "parsek_rw_head";
            tip = Rec("rec_tip", TerminalState.Landed);
            tip.ParentBranchPointId = null;
            tip.ChainId = "chain_1";
            tip.ChainIndex = 1;
            stage = Rec("rec_stage", TerminalState.Destroyed, MergeState.CommittedProvisional);

            var tree = new RecordingTree
            {
                Id = "tree_1",
                RootRecordingId = head.RecordingId,
                TreeName = "Cut launch",
            };
            foreach (Recording rec in new[] { head, tip, stage })
            {
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddCommittedInternal(rec);
            }
            RecordingStore.AddCommittedTreeForTesting(tree);

            rp = new RewindPoint
            {
                RewindPointId = "rp_1",
                BranchPointId = "bp_1",
                FocusSlotIndex = 0,
                ChildSlots = new List<ChildSlot> { Slot(0, "rec_head"), Slot(1, "rec_stage") }
            };
            return InstallScenario(rp);
        }

        [Fact]
        public void Stash_OnTheFirstPieceOfACutLaunch_ShowsFlyAndSealOnItsRow()
        {
            InstallCutLaunch(out Recording head, out Recording tip, out _, out _);

            Assert.True(UnfinishedFlightStashHandler.TryStash(head, out string reason), reason);

            Assert.Equal(MergeState.CommittedProvisional, tip.MergeState);
            Assert.True(EffectiveState.IsUnfinishedFlight(head));
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySeal,
                RecordingsTableUI.ResolveReFlyColumnAction(head));
            Assert.True(RecordingsTableUI.TryResolveUnfinishedFlightRewindPoint(
                head, out RewindPoint rp, out int slot));
            Assert.Equal("rp_1", rp.RewindPointId);
            Assert.Equal(0, slot);

            // The row gives its own Rewind up; the mission's line and the folder keep theirs.
            Assert.False(RecordingsTableUI.ShouldShowLegacyRewindButton(head, now: 200.0));
            Assert.True(RecordingsTableUI.ShouldShowGroupLegacyRewindButton(head, now: 200.0));
            Assert.True(RecordingsTableUI.MissionRewindForwardVisible(head, now: 200.0));
        }

        [Fact]
        public void SafelyEndedCutLaunch_ShowsFlyAndSealOnItsFirstPieceOnly()
        {
            InstallCutLaunch(out Recording head, out Recording tip, out Recording stage, out RewindPoint rp);

            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySealSafeEnding,
                RecordingsTableUI.ResolveReFlyColumnAction(head));
            Assert.True(RecordingsTableUI.TryResolveSafeEndingRewindPoint(
                head, out RewindPoint resolved, out int slot));
            Assert.Same(rp, resolved);
            Assert.Equal(0, slot);

            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.None,
                RecordingsTableUI.ResolveReFlyColumnAction(tip));
            Assert.False(RecordingsTableUI.TryResolveSafeEndingRewindPoint(
                tip, out resolved, out slot, out string reason));
            Assert.Equal("slotPeerAnchored", reason);
            Assert.Null(resolved);
            Assert.Equal(-1, slot);

            // Asking changes nothing: the slot stays closed and the launch keeps its Rewind.
            Assert.Equal(MergeState.Immutable, tip.MergeState);
            Assert.False(rp.ChildSlots[0].Stashed);
            Assert.False(EffectiveState.IsUnfinishedFlight(head));
            Assert.True(RecordingsTableUI.ShouldShowLegacyRewindButton(head, now: 200.0));
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySeal,
                RecordingsTableUI.ResolveReFlyColumnAction(stage));
        }

        // A Re-Fly merged over the good ending of a launch that began before the separation
        // replaces only its later piece; the first one still draws the slot's row.
        [Theory]
        [InlineData(TerminalState.Destroyed, false)]
        [InlineData(TerminalState.SubOrbital, false)]
        [InlineData(TerminalState.Destroyed, true)]
        public void CutLaunch_WhoseGoodEndingACrashReplaced_IsUnfinishedOnItsFirstPiece(
            TerminalState ending, bool reFlightCutToo)
        {
            ParsekScenario scenario = InstallCutLaunch(
                out Recording head, out Recording tip, out _, out RewindPoint rp);
            Recording crash = Rec("rec_crash", ending, MergeState.CommittedProvisional);
            Recording open = crash;
            if (reFlightCutToo)
            {
                crash.TerminalStateValue = null;
                crash.ChainId = "chain_2";
                crash.ChainIndex = 0;
                open = Rec("rec_crash_2", ending, MergeState.CommittedProvisional);
                open.ParentBranchPointId = null;
                open.ChainId = "chain_2";
                open.ChainIndex = 1;
            }
            foreach (Recording rec in reFlightCutToo ? new[] { crash, open } : new[] { crash })
            {
                RecordingStore.CommittedTrees[0].AddOrReplaceRecording(rec);
                RecordingStore.AddCommittedInternal(rec);
            }
            scenario.RecordingSupersedes.Add(new RecordingSupersedeRelation
            {
                RelationId = "sup_1",
                OldRecordingId = tip.RecordingId,
                NewRecordingId = crash.RecordingId
            });
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();

            Assert.True(EffectiveState.IsUnfinishedFlight(head));
            Assert.Contains(head, UnfinishedFlightsGroup.ComputeMembers());
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySeal,
                RecordingsTableUI.ResolveReFlyColumnAction(head));
            foreach (Recording rec in new[] { crash, open })
            {
                Assert.False(EffectiveState.IsUnfinishedFlight(rec));
                Assert.Equal(RecordingsTableUI.ReFlyColumnAction.None,
                    RecordingsTableUI.ResolveReFlyColumnAction(rec));
            }
            Assert.True(RecordingsTableUI.TryResolveUnfinishedFlightRewindPoint(
                head, out RewindPoint resolved, out int slot));
            Assert.Same(rp, resolved);
            Assert.Equal(0, slot);

            Assert.True(UnfinishedFlightSealHandler.TrySeal(head, out string reason), reason);
            Assert.Equal(MergeState.Immutable, open.MergeState);
            Assert.False(EffectiveState.IsUnfinishedFlight(head));
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.None,
                RecordingsTableUI.ResolveReFlyColumnAction(head));
        }

        // The Re-Fly dropped a second ship before it crashed, so it has a rewind point of its own
        // and its own row; the first piece must not offer the replaced landing again.
        [Fact]
        public void CutLaunch_WhoseReFlightHasItsOwnRewindPoint_OffersOnlyTheReFlight()
        {
            ParsekScenario scenario = InstallCutLaunch(
                out Recording head, out Recording tip, out Recording stage, out _);
            Recording crash = Rec("rec_crash", TerminalState.Destroyed, MergeState.CommittedProvisional);
            crash.ChildBranchPointId = "bp_2";
            var dropped = Rec("rec_dropped", TerminalState.Destroyed, MergeState.CommittedProvisional);
            dropped.ParentBranchPointId = "bp_2";
            RecordingTree tree = RecordingStore.CommittedTrees[0];
            foreach (Recording rec in new[] { crash, dropped })
            {
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddCommittedInternal(rec);
            }
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_2",
                Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { "rec_crash" },
                ChildRecordingIds = new List<string> { "rec_dropped" }
            });
            scenario.RewindPoints.Add(new RewindPoint
            {
                RewindPointId = "rp_2",
                BranchPointId = "bp_2",
                UT = 180.0,
                FocusSlotIndex = 0,
                ChildSlots = new List<ChildSlot> { Slot(0, "rec_crash"), Slot(1, "rec_dropped") }
            });
            scenario.RecordingSupersedes.Add(new RecordingSupersedeRelation
            {
                RelationId = "sup_1",
                OldRecordingId = tip.RecordingId,
                NewRecordingId = crash.RecordingId
            });
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();

            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.None,
                RecordingsTableUI.ResolveReFlyColumnAction(head));
            Assert.False(RecordingsTableUI.TryResolveSafeEndingRewindPoint(
                head, out _, out _, out string reason));
            Assert.Equal("endingReplaced", reason);
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySeal,
                RecordingsTableUI.ResolveReFlyColumnAction(crash));

            var lines = new List<string>();
            Action<string> before = ParsekLog.TestSinkForTesting;
            bool? verbose = ParsekLog.VerboseOverrideForTesting;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = lines.Add;
            try
            {
                for (int pass = 0; pass < 3; pass++)
                {
                    if (pass == 1) lines.Clear();
                    foreach (Recording rec in new[] { head, tip, stage, crash, dropped })
                        RecordingsTableUI.ResolveReFlyColumnAction(rec);
                }
            }
            finally
            {
                ParsekLog.TestSinkForTesting = before;
                ParsekLog.VerboseOverrideForTesting = verbose;
            }
            Assert.DoesNotContain(lines, l => l.Contains("IsUnfinishedFlight="));
        }

        [Fact]
        public void SafelyEndedShip_WhoseFirstRecordingWasReplaced_ShowsFlyOnTheReplacement()
        {
            var origin = Rec("rec_origin", TerminalState.Destroyed);
            var landed = Rec("rec_landed_again", TerminalState.Landed);
            var stage = Rec("rec_stage", TerminalState.Destroyed, MergeState.CommittedProvisional);
            foreach (Recording rec in new[] { origin, landed, stage })
                RecordingStore.AddCommittedInternal(rec);
            ParsekScenario scenario = InstallScenario(new RewindPoint
            {
                RewindPointId = "rp_1",
                BranchPointId = "bp_1",
                FocusSlotIndex = 1,
                ChildSlots = new List<ChildSlot> { Slot(0, "rec_origin"), Slot(1, "rec_stage") }
            });
            scenario.RecordingSupersedes.Add(new RecordingSupersedeRelation
            {
                RelationId = "sup_1",
                OldRecordingId = "rec_origin",
                NewRecordingId = "rec_landed_again"
            });
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();

            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySealSafeEnding,
                RecordingsTableUI.ResolveReFlyColumnAction(landed));
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.None,
                RecordingsTableUI.ResolveReFlyColumnAction(origin));
        }

        [Fact]
        public void Seal_OnALandedShip_EndsTheOfferOfFlyForGood_AlsoAfterASaveAndLoad()
        {
            ParsekScenario scenario = InstallCutLaunch(
                out Recording head, out Recording tip, out Recording stage, out RewindPoint rp);
            bool sealedWhenSaved = false;
            UnfinishedFlightSealHandler.SavePersistentForTesting = () =>
            {
                sealedWhenSaved = rp.ChildSlots[0].SealedForGood;
                return true;
            };
            try
            {
                Assert.True(UnfinishedFlightSealHandler.TrySeal(head, out string reason), reason);
            }
            finally
            {
                UnfinishedFlightSealHandler.ResetForTesting();
            }

            Assert.True(sealedWhenSaved);
            Assert.Equal(MergeState.Immutable, tip.MergeState);
            Assert.False(rp.ChildSlots[1].SealedForGood);
            Assert.Single(scenario.RewindPoints);
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySeal,
                RecordingsTableUI.ResolveReFlyColumnAction(stage));
            foreach (Recording rec in new[] { head, tip })
                Assert.Equal(RecordingsTableUI.ReFlyColumnAction.None,
                    RecordingsTableUI.ResolveReFlyColumnAction(rec));
            Assert.False(UnfinishedFlightStashHandler.TryStash(head, out string stashReason));
            Assert.Equal("sealedForGood", stashReason);

            var node = new ConfigNode("TEST");
            foreach (ChildSlot slot in rp.ChildSlots)
                slot.SaveInto(node);
            ConfigNode[] saved = node.GetNodes("CHILD_SLOT");
            Assert.True(ChildSlot.LoadFrom(saved[0]).SealedForGood);
            Assert.False(saved[1].HasValue("sealedForGood"));
            Assert.False(ChildSlot.LoadFrom(saved[1]).SealedForGood);
        }

        [Fact]
        public void Seal_OnAShipThatDroppedTwoOthers_StaysAfterTheNewerPointIsGone()
        {
            ParsekScenario scenario = InstallCutLaunch(
                out Recording head, out _, out Recording stage, out RewindPoint rp);
            var relay = Rec("rec_relay", TerminalState.Destroyed, MergeState.CommittedProvisional);
            relay.ParentBranchPointId = "bp_0";
            RecordingStore.CommittedTrees[0].AddOrReplaceRecording(relay);
            RecordingStore.AddCommittedInternal(relay);
            rp.UT = 150.0;
            rp.SessionProvisional = false;
            scenario.RewindPoints.Insert(0, new RewindPoint
            {
                RewindPointId = "rp_0",
                BranchPointId = "bp_0",
                UT = 120.0,
                FocusSlotIndex = 0,
                ChildSlots = new List<ChildSlot> { Slot(0, "rec_head"), Slot(1, "rec_relay") }
            });

            Assert.True(UnfinishedFlightSealHandler.TrySeal(head, out string reason), reason);
            Assert.True(UnfinishedFlightSealHandler.TrySeal(stage, out reason), reason);

            RewindPoint left = Assert.Single(scenario.RewindPoints);
            Assert.Equal("rp_0", left.RewindPointId);
            Assert.False(left.ChildSlots[1].SealedForGood);
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.None,
                RecordingsTableUI.ResolveReFlyColumnAction(head));
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySeal,
                RecordingsTableUI.ResolveReFlyColumnAction(relay));
        }

        [Fact]
        public void Seal_AfterAStash_ClosesTheCutLaunchAgain()
        {
            InstallCutLaunch(out Recording head, out Recording tip, out _, out _);
            Assert.True(UnfinishedFlightStashHandler.TryStash(head, out _));
            Assert.True(UnfinishedFlightSealHandler.TrySeal(head, out string reason), reason);

            Assert.Equal(MergeState.Immutable, tip.MergeState);
            Assert.False(EffectiveState.IsUnfinishedFlight(head));
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.None,
                RecordingsTableUI.ResolveReFlyColumnAction(head));
        }

        [Fact]
        public void TryStash_DestroyedAutoIncludedRow_ReturnsAlreadyUnfinishedFlightAndLogsWarning()
        {
            var crashed = Rec("rec_crashed", TerminalState.Destroyed);
            RecordingStore.AddRecordingWithTreeForTesting(crashed, "tree_1");
            InstallScenario(new RewindPoint
            {
                RewindPointId = "rp_1",
                BranchPointId = "bp_1",
                FocusSlotIndex = 0,
                ChildSlots = new List<ChildSlot> { Slot(0, "rec_crashed") }
            });

            bool ok = UnfinishedFlightStashHandler.TryStash(crashed, out string reason);

            Assert.False(ok);
            Assert.Equal("alreadyUnfinishedFlight", reason);
            Assert.Contains(logLines, l =>
                l.Contains("[WARN]")
                && l.Contains("[UnfinishedFlights]")
                && l.Contains("Stash unavailable")
                && l.Contains("reason=alreadyUnfinishedFlight"));
        }

        [Theory]
        [InlineData(TerminalState.Recovered)]
        [InlineData(TerminalState.Docked)]
        [InlineData(TerminalState.Boarded)]
        public void TryStash_WorldInteractingTerminal_ReturnsUnsafeTerminalWithoutVersionBump(
            TerminalState terminal)
        {
            var rec = Rec("rec_unsafe", terminal);
            RecordingStore.AddRecordingWithTreeForTesting(rec, "tree_1");
            var rp = new RewindPoint
            {
                RewindPointId = "rp_1",
                BranchPointId = "bp_1",
                FocusSlotIndex = 0,
                ChildSlots = new List<ChildSlot> { Slot(0, "rec_unsafe") }
            };
            var scenario = InstallScenario(rp);
            int versionBefore = scenario.SupersedeStateVersion;

            bool ok = UnfinishedFlightStashHandler.TryStash(rec, out string reason);

            Assert.False(ok);
            Assert.Equal("unsafeTerminal:" + terminal, reason);
            Assert.False(rp.ChildSlots[0].Stashed);
            Assert.Null(rp.ChildSlots[0].StashedRealTime);
            Assert.Equal(versionBefore, scenario.SupersedeStateVersion);
            Assert.Contains(logLines, l =>
                l.Contains("[WARN]")
                && l.Contains("[UnfinishedFlights]")
                && l.Contains("Stash unavailable")
                && l.Contains("reason=unsafeTerminal:" + terminal));
        }

        [Fact]
        public void TryStash_RecordingScopedFundsEarningAction_RefusedByTheValueGate()
        {
            var landed = Rec("rec_landed", TerminalState.Landed);
            RecordingStore.AddRecordingWithTreeForTesting(landed, "tree_1");
            var rp = new RewindPoint
            {
                RewindPointId = "rp_1",
                BranchPointId = "bp_1",
                FocusSlotIndex = 0,
                ChildSlots = new List<ChildSlot>
                {
                    Slot(0, "rec_focus"),
                    Slot(1, "rec_landed")
                }
            };
            var scenario = InstallScenario(rp);
            int versionBefore = scenario.SupersedeStateVersion;
            Ledger.AddAction(RecordingScopedAction(
                GameActionType.FundsEarning,
                "rec_landed",
                "act_funds"));

            bool ok = UnfinishedFlightStashHandler.TryStash(landed, out string reason);

            Assert.False(ok);
            Assert.Equal("recordingAction:FundsEarning:act_funds", reason);
            Assert.False(rp.ChildSlots[1].Stashed);
            Assert.Equal(versionBefore, scenario.SupersedeStateVersion);
        }

        [Fact]
        public void TryStash_RecordingScopedScienceEarningAction_ReturnsRecordingActionWithoutVersionBump()
        {
            var landed = Rec("rec_landed", TerminalState.Landed);
            RecordingStore.AddRecordingWithTreeForTesting(landed, "tree_1");
            var rp = new RewindPoint
            {
                RewindPointId = "rp_1",
                BranchPointId = "bp_1",
                FocusSlotIndex = 0,
                ChildSlots = new List<ChildSlot>
                {
                    Slot(0, "rec_focus"),
                    Slot(1, "rec_landed")
                }
            };
            var scenario = InstallScenario(rp);
            int versionBefore = scenario.SupersedeStateVersion;
            Ledger.AddAction(RecordingScopedAction(
                GameActionType.ScienceEarning,
                "rec_landed",
                "act_sci"));

            bool ok = UnfinishedFlightStashHandler.TryStash(landed, out string reason);

            Assert.False(ok);
            Assert.Equal("recordingAction:ScienceEarning:act_sci", reason);
            Assert.False(rp.ChildSlots[1].Stashed);
            Assert.Null(rp.ChildSlots[1].StashedRealTime);
            Assert.Equal(versionBefore, scenario.SupersedeStateVersion);
            Assert.Contains(logLines, l =>
                l.Contains("[WARN]")
                && l.Contains("[UnfinishedFlights]")
                && l.Contains("Stash unavailable")
                && l.Contains("reason=recordingAction:ScienceEarning:act_sci"));
        }

        // Design section 2.12 Rule 1: a flight-tagged spend is a sealing row too.
        [Fact]
        public void TryStash_RecordingScopedScienceSpendingAction_RefusedByTheValueGate()
        {
            var landed = Rec("rec_landed", TerminalState.Landed);
            RecordingStore.AddRecordingWithTreeForTesting(landed, "tree_1");
            var rp = new RewindPoint
            {
                RewindPointId = "rp_1",
                BranchPointId = "bp_1",
                FocusSlotIndex = 0,
                ChildSlots = new List<ChildSlot>
                {
                    Slot(0, "rec_focus"),
                    Slot(1, "rec_landed")
                }
            };
            var scenario = InstallScenario(rp);
            int versionBefore = scenario.SupersedeStateVersion;
            Ledger.AddAction(RecordingScopedAction(
                GameActionType.ScienceSpending,
                "rec_landed",
                "act_sci_spend"));

            bool ok = UnfinishedFlightStashHandler.TryStash(landed, out string reason);

            Assert.False(ok);
            Assert.Equal("recordingAction:ScienceSpending:act_sci_spend", reason);
            Assert.False(rp.ChildSlots[1].Stashed);
            Assert.Equal(versionBefore, scenario.SupersedeStateVersion);
        }

        [Fact]
        public void TryStash_AlreadyStashedSlot_ReturnsFalseWithoutVersionBump()
        {
            var landed = Rec("rec_landed", TerminalState.Landed);
            RecordingStore.AddRecordingWithTreeForTesting(landed, "tree_1");
            var rp = new RewindPoint
            {
                RewindPointId = "rp_1",
                BranchPointId = "bp_1",
                FocusSlotIndex = 0,
                ChildSlots = new List<ChildSlot>
                {
                    new ChildSlot
                    {
                        SlotIndex = 0,
                        OriginChildRecordingId = "rec_landed",
                        Controllable = true,
                        Stashed = true,
                        StashedRealTime = "2026-04-29T08:00:00.0000000Z",
                    }
                }
            };
            var scenario = InstallScenario(rp);
            int versionBefore = scenario.SupersedeStateVersion;

            bool ok = UnfinishedFlightStashHandler.TryStash(landed, out string reason);

            Assert.False(ok);
            Assert.Equal("alreadyStashed", reason);
            Assert.Equal(versionBefore, scenario.SupersedeStateVersion);
            Assert.Equal("2026-04-29T08:00:00.0000000Z", rp.ChildSlots[0].StashedRealTime);
            Assert.Contains(logLines, l =>
                l.Contains("[WARN]")
                && l.Contains("[UnfinishedFlights]")
                && l.Contains("Stash unavailable")
                && l.Contains("reason=alreadyStashed"));
        }

        [Fact]
        public void TryStash_MissingSlot_ReturnsFalseAndLogsError()
        {
            var landed = Rec("rec_landed", TerminalState.Landed);
            RecordingStore.AddRecordingWithTreeForTesting(landed, "tree_1");
            InstallScenario(new RewindPoint
            {
                RewindPointId = "rp_1",
                BranchPointId = "bp_1",
                ChildSlots = new List<ChildSlot> { Slot(0, "rec_other") }
            });

            bool ok = UnfinishedFlightStashHandler.TryStash(landed, out string reason);

            Assert.False(ok);
            Assert.Equal("noMatchingRpSlot", reason);
            Assert.Contains(logLines, l =>
                l.Contains("[ERROR]")
                && l.Contains("[UnfinishedFlights]")
                && l.Contains("Stash could not resolve slot")
                && l.Contains("rec=rec_landed"));
        }
    }
}
