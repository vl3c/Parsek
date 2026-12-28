using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Pins the M6 "Record Supply Run" helper: the pure
    /// <see cref="RouteRunPrompt.ShouldPrompt"/> decision table (eligible
    /// prompts once; dismissed / already-prompted / near-miss / batch /
    /// restore never prompt), the <see cref="RouteRunPrompt.NotifyTreeCommittedCore"/>
    /// commit hook against the real <see cref="RouteCandidateFinder"/>
    /// classification, and the RouteStore-owned prompted-tree-id persistence
    /// (sparse PROMPTED_ROUTE_CANDIDATES node: round-trip, empty-set byte
    /// identity, stale-id sweep). Touches RouteStore + RecordingStore +
    /// ParsekLog shared static state, so the class is Sequential with full
    /// resets in constructor and Dispose (the RouteCandidateDismissTests
    /// pattern).
    /// </summary>
    [Collection("Sequential")]
    public class RouteRunPromptTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();

        public RouteRunPromptTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (msg, dur) => screenMessages.Add(msg);
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            RouteRunPrompt.ResetForTesting();
            MissionStore.ResetForTesting();
            logLines.Clear();
        }

        public void Dispose()
        {
            MissionStore.ResetForTesting();
            RouteRunPrompt.ResetForTesting();
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------
        // A flight whose route sleeps (RouteStore.DormantRoutes)
        // ------------------------------------------------------------------

        // The flight has a running route; the part after its last undock (UT 160) is re-flown and merged.
        private static RecordingTree WithItsRouteAsleep()
        {
            RecordingTree tree = BuildEligibleTree("t-ss");
            RecordingStore.AddCommittedTreeForTesting(tree);
            Route route = new RouteFixtureBuilder().WithId("mine").WithName("Station Supply").WithStatus(RouteStatus.Active)
                .WithBackingMissionTreeId("t-ss").WithRecordingId("mid")
                .WithSourceRef(new RouteSourceRef { RecordingId = "mid", TreeId = "t-ss" })
                .WithOrigin(new RouteEndpoint { BodyName = "Kerbin", IsSurface = true })
                .WithStop(new RouteStop
                {
                    Endpoint = new RouteEndpoint { BodyName = "Mun", VesselPersistentId = 9001 },
                    ConnectionKind = RouteConnectionKind.DockingPort,
                    DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 50 } },
                }).Build();
            route.CreatedUT = 900.0;
            RouteStore.InstallRoutesAtRewind(new List<Route> { route }, new List<Route>());
            ReconciliationBundle.Restore(ReconciliationBundle.Capture(), 160.0);
            Assert.True(Assert.Single(RouteStore.DormantRoutes).RunsWhenBack);
            Assert.Empty(RouteStore.CommittedRoutes);
            return tree;
        }

        private static int Offered()
        {
            RouteCandidateFinder.DeriveCandidatesAndNearMisses(out List<RouteCandidate> offered, out _);
            return offered.Count;
        }

        // catches: the flight announced and listed as a new route while its own sleeps, so that a second route
        // takes the first one's place with its name and cargo list.
        [Fact]
        public void ASleepingRoute_ItsFlightIsNotOfferedAgain()
        {
            RecordingTree tree = WithItsRouteAsleep();

            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);

            Assert.Empty(screenMessages);
            Assert.Null(RouteRunPrompt.PendingPromptTreeId);
            Assert.Equal(0, Offered());
        }

        // catches: a flight never offered again although the player deleted its sleeping route.
        [Fact]
        public void ASleepingRoute_Deleted_ItsFlightIsOfferedAgain()
        {
            WithItsRouteAsleep();
            Assert.True(RouteStore.RemoveDormantRoute("mine"));
            Assert.Equal(1, Offered());
        }

        // ------------------------------------------------------------------
        // ShouldPrompt: pure decision table
        // ------------------------------------------------------------------

        private static readonly string[] Empty = new string[0];

        // catches: the happy path not prompting (an eligible first commit is
        // the whole point of the helper).
        [Fact]
        public void ShouldPrompt_EligibleFirstCommit_True()
        {
            bool ok = RouteRunPrompt.ShouldPrompt(
                "t1", true, Empty, Empty, false, false, out string reason);

            Assert.True(ok);
            Assert.Equal("eligible-first-commit", reason);
        }

        // catches: a null/empty tree id slipping through into the prompted set.
        [Fact]
        public void ShouldPrompt_NoTreeId_False()
        {
            Assert.False(RouteRunPrompt.ShouldPrompt(
                null, true, Empty, Empty, false, false, out string r1));
            Assert.Equal("no-tree-id", r1);
            Assert.False(RouteRunPrompt.ShouldPrompt(
                "", true, Empty, Empty, false, false, out string r2));
            Assert.Equal("no-tree-id", r2);
        }

        // catches: prompts firing during an in-game test batch (tests commit
        // trees constantly; a prompt would burn the tree's one shot AND leave
        // UI state behind).
        [Fact]
        public void ShouldPrompt_TestBatchActive_False()
        {
            Assert.False(RouteRunPrompt.ShouldPrompt(
                "t1", true, Empty, Empty, true, false, out string reason));
            Assert.Equal("test-batch-active", reason);
        }

        // catches: prompts firing inside a restore window (the commit is
        // machinery, not a player flight ending).
        [Fact]
        public void ShouldPrompt_RestoreWindowActive_False()
        {
            Assert.False(RouteRunPrompt.ShouldPrompt(
                "t1", true, Empty, Empty, false, true, out string reason));
            Assert.Equal("restore-window-active", reason);
        }

        // catches: a player-dismissed tree being re-prompted (dismiss means
        // "stop suggesting this tree", full stop).
        [Fact]
        public void ShouldPrompt_Dismissed_False()
        {
            Assert.False(RouteRunPrompt.ShouldPrompt(
                "t1", true, Empty, new[] { "t1" }, false, false, out string reason));
            Assert.Equal("dismissed", reason);
        }

        // catches: a second commit of the same tree re-prompting (the
        // at-most-once contract).
        [Fact]
        public void ShouldPrompt_AlreadyPrompted_False()
        {
            Assert.False(RouteRunPrompt.ShouldPrompt(
                "t1", true, new[] { "t1" }, Empty, false, false, out string reason));
            Assert.Equal("already-prompted", reason);
        }

        // catches: a near-miss (ineligible / not sealed) prompting.
        [Fact]
        public void ShouldPrompt_NotEligible_False()
        {
            Assert.False(RouteRunPrompt.ShouldPrompt(
                "t1", false, Empty, Empty, false, false, out string reason));
            Assert.Equal("not-eligible-candidate", reason);
        }

        // ------------------------------------------------------------------
        // NotifyTreeCommittedCore: real finder classification + one-shot arm
        // ------------------------------------------------------------------

        // catches: an eligible committed tree not arming the banner, not
        // persisting the prompted id, or not announcing via ScreenMessage.
        [Fact]
        public void Notify_EligibleTree_ArmsOnceAndPersists()
        {
            RecordingTree tree = BuildEligibleTree("t-arm");
            tree.TreeName = "Mun Fuel Run";

            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);

            Assert.True(RouteRunPrompt.HasPendingPrompt);
            Assert.Equal("t-arm", RouteRunPrompt.PendingPromptTreeId);
            Assert.Equal("Mun Fuel Run", RouteRunPrompt.PendingPromptLabel);
            Assert.True(RouteStore.IsCandidatePrompted("t-arm"));
            Assert.Contains(logLines, l =>
                l.Contains("[INFO]") && l.Contains("[Route]")
                && l.Contains("RouteRunPrompt armed")
                && l.Contains("tree=t-arm")
                && l.Contains("name='Mun Fuel Run'"));
            Assert.Contains(screenMessages, m => m.Contains("qualifies as a Supply Route"));
        }

        // catches: the offer counted as made while the scene load drops its line, so nothing
        // tells the player and a crash before the next scene loses it for good.
        [Fact]
        public void Notify_WhileASceneLoads_TheOfferWaitsAndIsNotCountedAsMade()
        {
            ParsekLog.ScreenMessageSinkForTesting = null;
            StartupNotices.ResetForTesting();
            RecordingTree tree = BuildEligibleTree("t-load");

            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);

            Assert.False(RouteStore.IsCandidatePrompted("t-load"));
            Assert.Equal(1, StartupNotices.PendingCount);
            Assert.Equal("t-load", RouteRunPrompt.PendingPromptTreeId);
        }

        private const string OfferText =
            "This flight qualifies as a Supply Route - open Logistics to create it";

        // Raises the offer the way a scene load does (stock drops the post), as `treeId`'s.
        private RecordingTree OfferDuringALoad(string treeId)
        {
            StartupNotices.ResetForTesting();
            RecordingTree tree = BuildEligibleTree(treeId);
            RecordingStore.AddCommittedTreeForTesting(tree);
            var sink = ParsekLog.ScreenMessageSinkForTesting;
            ParsekLog.ScreenMessageSinkForTesting = null;
            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);
            ParsekLog.ScreenMessageSinkForTesting = sink;
            return tree;
        }

        private static void SettleIn(GameScenes scene)
        {
            var poster = new StartupNoticePoster();
            poster.Tick(scene, true, 0f, ParsekLog.TryScreenMessage);
            poster.Tick(scene, true, 3f, ParsekLog.TryScreenMessage);
        }

        [Fact]
        public void Notify_WhileASceneLoads_TheOfferIsShownAndCountedInTheNextScene()
        {
            OfferDuringALoad("t-next");

            SettleIn(GameScenes.SPACECENTER);

            Assert.Equal(new[] { OfferText }, screenMessages);
            Assert.True(RouteStore.IsCandidatePrompted("t-next"));
            Assert.Null(RouteRunPrompt.UnseenOfferTreeId);
        }

        // catches: a crash between the merge's save and the next scene losing the offer for good
        // (the flight is committed in that save, so no later commit asks again).
        [Fact]
        public void UnseenOffer_SurvivesACrashThroughTheSave()
        {
            OfferDuringALoad("t-crash");
            var saved = new ConfigNode("SCENARIO");
            RouteStore.SaveRoutesTo(saved);

            // The next process: nothing in memory, the save loads.
            StartupNotices.ResetForTesting();
            RouteRunPrompt.ResetForSaveLoad("test-cold-load");
            RouteStore.LoadRoutesFrom(saved);
            Assert.False(RouteStore.IsCandidatePrompted("t-crash"));
            RouteRunPrompt.ResumeUnseenOffer(saved);
            if (RouteRunPrompt.UnseenOfferTreeId != null)
                SettleIn(GameScenes.SPACECENTER);

            Assert.Equal(new[] { OfferText }, screenMessages);
            Assert.True(RouteStore.IsCandidatePrompted("t-crash"));

            // Once seen it is an ordinary asked-about tree: the next save carries no open offer.
            var savedAfter = new ConfigNode("SCENARIO");
            RouteStore.SaveRoutesTo(savedAfter);
            ConfigNode node = savedAfter.GetNode("PROMPTED_ROUTE_CANDIDATES");
            Assert.Equal(new[] { "t-crash" }, node.GetValues("treeId"));
            Assert.Null(node.GetValue(RouteRunPrompt.UnseenOfferValueName));
            screenMessages.Clear();
            RouteRunPrompt.ResumeUnseenOffer(savedAfter);
            Assert.Empty(screenMessages);
        }

        // catches: the offer spent at the main menu (a flight left for it), where nothing can act
        // on it; the save keeps it for the next load.
        [Fact]
        public void UnseenOffer_IsNotSpentAtTheMainMenu()
        {
            OfferDuringALoad("t-menu");

            SettleIn(GameScenes.MAINMENU);

            Assert.Empty(screenMessages);
            Assert.False(RouteStore.IsCandidatePrompted("t-menu"));
            Assert.Equal("t-menu", RouteRunPrompt.UnseenOfferTreeId);
        }

        // catches: one save's waiting offer posted in the save the player loads next.
        [Fact]
        public void UnseenOffer_IsDroppedWhenAnotherSaveLoads()
        {
            OfferDuringALoad("t-other-save");

            RouteRunPrompt.ResetForSaveLoad("test-cold-load");
            SettleIn(GameScenes.SPACECENTER);

            Assert.Empty(screenMessages);
            Assert.False(RouteStore.IsCandidatePrompted("t-other-save"));
        }

        // catches: the message still coming after the player answered the banner.
        [Fact]
        public void UnseenOffer_AnsweredOnTheBannerFirst_CountsAsMadeAndSaysNothingMore()
        {
            OfferDuringALoad("t-banner");

            RouteRunPrompt.ClearPendingPrompt("opened-logistics");
            Assert.True(RouteStore.IsCandidatePrompted("t-banner"));
            SettleIn(GameScenes.SPACECENTER);

            Assert.Empty(screenMessages);
        }

        // catches: the banner naming the raw launch TreeName after the player renamed the
        // mission (design 7.10: display readers show the mission's current name).
        [Fact]
        public void Notify_RenamedMission_BannerShowsTheMissionName()
        {
            RecordingTree tree = BuildEligibleTree("t-renamed");
            tree.TreeName = "Kerbal X";
            MissionStore.EnsureDefaultsForTrees(new[] { tree });
            MissionStore.RenameMission(MissionStore.FindOriginalMission("t-renamed"), "Mun Tanker");

            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);

            Assert.Equal("Mun Tanker", RouteRunPrompt.PendingPromptLabel);
        }

        // catches: a second commit of the same tree re-prompting after the
        // player already saw (and cleared) the first banner.
        [Fact]
        public void Notify_SecondCommitOfSameTree_NeverRePrompts()
        {
            RecordingTree tree = BuildEligibleTree("t-once");
            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);
            RouteRunPrompt.ClearPendingPrompt("test-acted");
            screenMessages.Clear();

            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);

            Assert.False(RouteRunPrompt.HasPendingPrompt);
            Assert.Empty(screenMessages);
            Assert.Contains(logLines, l =>
                l.Contains("RouteRunPrompt skipped") && l.Contains("reason=already-prompted"));
        }

        // catches: a dismissed tree prompting (the finder already skips it,
        // and the predicate must also refuse independently).
        [Fact]
        public void Notify_DismissedTree_NeverPrompts()
        {
            RecordingTree tree = BuildEligibleTree("t-dis");
            RouteStore.DismissCandidateTree("t-dis", "Dismissed Run");

            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);

            Assert.False(RouteRunPrompt.HasPendingPrompt);
            Assert.False(RouteStore.IsCandidatePrompted("t-dis"));
            Assert.Contains(logLines, l =>
                l.Contains("RouteRunPrompt skipped") && l.Contains("reason=dismissed"));
        }

        // The first commit after the undock comes with the transporter's Re-Fly slot open: it
        // is the commit that must prompt. (ROUTE-NOT-OFFERED-OPEN-REFLY)
        [Fact]
        public void Notify_FlightThatCanStillBeReflown_Prompts()
        {
            RecordingTree tree = BuildEligibleTree("t-open");
            tree.Recordings["mid"].MergeState = MergeState.CommittedProvisional;

            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);

            Assert.True(RouteRunPrompt.HasPendingPrompt);
            Assert.Equal("t-open", RouteRunPrompt.PendingPromptTreeId);
        }

        // catches: a near-miss commit (here: a flight still being flown) prompting, OR burning
        // the tree's one shot - a later finished commit must still be able to prompt.
        [Fact]
        public void Notify_NearMissTree_NoPromptAndNoShotBurned()
        {
            RecordingTree tree = BuildEligibleTree("t-nm");
            tree.Recordings["mid"].MergeState = MergeState.NotCommitted;

            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);

            Assert.False(RouteRunPrompt.HasPendingPrompt);
            Assert.False(RouteStore.IsCandidatePrompted("t-nm"));
            Assert.Contains(logLines, l =>
                l.Contains("RouteRunPrompt skipped") && l.Contains("reason=not-eligible-candidate"));

            tree.Recordings["mid"].MergeState = MergeState.Immutable;
            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);
            Assert.True(RouteRunPrompt.HasPendingPrompt);
        }

        // catches: batch / restore gates leaking a prompt or burning the shot
        // (a batch-committed tree must still prompt on a later player commit).
        [Fact]
        public void Notify_BatchOrRestoreGate_NoPromptAndNoShotBurned()
        {
            RecordingTree tree = BuildEligibleTree("t-gate");

            RouteRunPrompt.NotifyTreeCommittedCore(tree, testBatchActive: true, restoreWindowActive: false);
            Assert.False(RouteRunPrompt.HasPendingPrompt);
            Assert.False(RouteStore.IsCandidatePrompted("t-gate"));

            RouteRunPrompt.NotifyTreeCommittedCore(tree, testBatchActive: false, restoreWindowActive: true);
            Assert.False(RouteRunPrompt.HasPendingPrompt);
            Assert.False(RouteStore.IsCandidatePrompted("t-gate"));

            // Gates lifted: prompts normally.
            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);
            Assert.True(RouteRunPrompt.HasPendingPrompt);
        }

        // catches: a null tree throwing out of the commit path.
        [Fact]
        public void Notify_NullTree_QuietNoOp()
        {
            RouteRunPrompt.NotifyTreeCommittedCore(null, false, false);

            Assert.False(RouteRunPrompt.HasPendingPrompt);
            Assert.Contains(logLines, l =>
                l.Contains("RouteRunPrompt skipped") && l.Contains("reason=no-tree-id"));
        }

        // catches: ClearPendingPromptIfTree clearing someone else's banner.
        [Fact]
        public void ClearPendingPromptIfTree_OnlyMatchingTree()
        {
            RecordingTree tree = BuildEligibleTree("t-clear");
            RouteRunPrompt.NotifyTreeCommittedCore(tree, false, false);

            RouteRunPrompt.ClearPendingPromptIfTree("t-other", "route-created");
            Assert.True(RouteRunPrompt.HasPendingPrompt);

            RouteRunPrompt.ClearPendingPromptIfTree("t-clear", "route-created");
            Assert.False(RouteRunPrompt.HasPendingPrompt);
            Assert.Contains(logLines, l =>
                l.Contains("RouteRunPrompt cleared")
                && l.Contains("tree=t-clear")
                && l.Contains("reason=route-created"));
        }

        // ------------------------------------------------------------------
        // Prompted-set persistence: sparse node + round-trip + sweep
        // ------------------------------------------------------------------

        // catches: MarkCandidatePrompted mutating silently or missing the
        // dup/null no-op contract.
        [Fact]
        public void MarkCandidatePrompted_HappyDupAndNull()
        {
            Assert.True(RouteStore.MarkCandidatePrompted("t-p", "P Run"));
            Assert.True(RouteStore.IsCandidatePrompted("t-p"));
            Assert.Contains(logLines, l =>
                l.Contains("[INFO]") && l.Contains("Candidate prompted")
                && l.Contains("treeId=t-p") && l.Contains("name='P Run'"));

            Assert.False(RouteStore.MarkCandidatePrompted("t-p", "P Run"));
            Assert.False(RouteStore.MarkCandidatePrompted(null, "x"));
            Assert.False(RouteStore.MarkCandidatePrompted("", "x"));
        }

        // catches: an empty prompted set leaking a PROMPTED_ROUTE_CANDIDATES
        // node into the save (byte identity for saves without prompts), or a
        // stale node from a prior save surviving an empty-set save.
        [Fact]
        public void SaveRoutesTo_EmptyPromptedSet_WritesNothingAndStripsStaleNode()
        {
            var parent = new ConfigNode("SCENARIO");
            parent.AddNode("PROMPTED_ROUTE_CANDIDATES").AddValue("treeId", "stale");

            RouteStore.SaveRoutesTo(parent);

            Assert.Null(parent.GetNode("PROMPTED_ROUTE_CANDIDATES"));
        }

        // catches: a save written WITHOUT the node not loading to an empty set
        // (old saves must behave as "nothing ever prompted").
        [Fact]
        public void Load_SaveWithoutPromptedNode_EmptySet()
        {
            RouteStore.MarkCandidatePrompted("t-leftover", "Leftover");
            var parent = new ConfigNode("SCENARIO"); // no PROMPTED node

            RouteStore.LoadRoutesFrom(parent);

            Assert.Empty(RouteStore.PromptedCandidateTreeIds);
        }

        // catches: the prompted set not surviving a save/load round-trip
        // (wholesale replace semantics, sibling-of-ROUTES load order).
        [Fact]
        public void SaveLoad_RoundTrip_PersistsPromptedIds()
        {
            RecordingStore.AddCommittedTreeForTesting(new RecordingTree { Id = "t-a" });
            RecordingStore.AddCommittedTreeForTesting(new RecordingTree { Id = "t-b" });
            RouteStore.MarkCandidatePrompted("t-a", "A");
            RouteStore.MarkCandidatePrompted("t-b", "B");

            var parent = new ConfigNode("SCENARIO");
            RouteStore.SaveRoutesTo(parent);

            ConfigNode promptedNode = parent.GetNode("PROMPTED_ROUTE_CANDIDATES");
            Assert.NotNull(promptedNode);
            Assert.Equal(2, promptedNode.GetValues("treeId").Length);

            RouteStore.MarkCandidatePrompted("t-leftover", "Leftover");
            RouteStore.LoadRoutesFrom(parent);

            Assert.True(RouteStore.IsCandidatePrompted("t-a"));
            Assert.True(RouteStore.IsCandidatePrompted("t-b"));
            Assert.False(RouteStore.IsCandidatePrompted("t-leftover"));
        }

        // catches: stale prompted ids of deleted / pruned trees lingering
        // forever (and the sweep Verbose count going missing).
        [Fact]
        public void LoadRoutesFrom_SweepsStalePromptedIds()
        {
            RecordingStore.AddCommittedTreeForTesting(new RecordingTree { Id = "t-live" });
            RouteStore.MarkCandidatePrompted("t-live", "Live");
            RouteStore.MarkCandidatePrompted("t-gone", "Gone");

            var parent = new ConfigNode("SCENARIO");
            RouteStore.SaveRoutesTo(parent);

            RouteStore.LoadRoutesFrom(parent);

            Assert.True(RouteStore.IsCandidatePrompted("t-live"));
            Assert.False(RouteStore.IsCandidatePrompted("t-gone"));
            Assert.Contains(logLines, l =>
                l.Contains("SweepStalePromptedCandidates")
                && l.Contains("swept=1")
                && l.Contains("kept=1"));
        }

        // catches: ResetForTesting leaking the prompted set into the next test.
        [Fact]
        public void ResetForTesting_ClearsPromptedSet()
        {
            RouteStore.MarkCandidatePrompted("t-reset", "Reset");
            Assert.True(RouteStore.IsCandidatePrompted("t-reset"));

            RouteStore.ResetForTesting();

            Assert.False(RouteStore.IsCandidatePrompted("t-reset"));
            Assert.Empty(RouteStore.PromptedCandidateTreeIds);
        }

        // ------------------------------------------------------------------
        // Fixture: sealed eligible tree (the RouteCandidateDismissTests shape).
        // ------------------------------------------------------------------

        internal static RecordingTree BuildEligibleTree(string treeId)
        {
            var tree = new RecordingTree
            {
                Id = treeId,
                RootRecordingId = "root",
                ActiveRecordingId = null
            };
            tree.BranchPoints = new List<BranchPoint>
            {
                new BranchPoint { Id = "bp-dock", ParentRecordingIds = new List<string> { "root" } },
                new BranchPoint { Id = "bp-undock", ParentRecordingIds = new List<string> { "mid" } }
            };
            tree.AddOrReplaceRecording(new Recording
            {
                RecordingId = "root",
                TreeId = treeId,
                ParentBranchPointId = null,
                StartBodyName = "Kerbin",
                LaunchSiteName = "LaunchPad"
            });
            tree.AddOrReplaceRecording(new Recording
            {
                RecordingId = "mid",
                TreeId = treeId,
                ParentBranchPointId = "bp-dock",
                RouteConnectionWindows = new List<RouteConnectionWindow> { BuildDeliveryWindow() }
            });
            tree.AddOrReplaceRecording(new Recording
            {
                RecordingId = "post",
                TreeId = treeId,
                ParentBranchPointId = "bp-undock"
            });
            return tree;
        }

        private static RouteConnectionWindow BuildDeliveryWindow()
        {
            return new RouteConnectionWindow
            {
                WindowId = "window",
                DockUT = 100.0,
                UndockUT = 160.0,
                TransferTargetVesselPid = 9001,
                TransferKind = RouteConnectionKind.DockingPort,
                DockTransportResources = Manifest(80.0, 100.0),
                UndockTransportResources = Manifest(30.0, 100.0),
                DockEndpointResources = Manifest(0.0, 200.0),
                UndockEndpointResources = Manifest(50.0, 200.0),
                EndpointAtDock = new RouteEndpoint
                {
                    VesselPersistentId = 9001,
                    BodyName = "Mun",
                    Latitude = 1.0,
                    Longitude = 2.0,
                    Altitude = 3.0,
                    IsSurface = true
                },
                TransferEndpointSituation = 4
            };
        }

        private static Dictionary<string, ResourceAmount> Manifest(double amount, double maxAmount)
        {
            return new Dictionary<string, ResourceAmount>
            {
                ["LiquidFuel"] = new ResourceAmount { amount = amount, maxAmount = maxAmount }
            };
        }
    }
}
