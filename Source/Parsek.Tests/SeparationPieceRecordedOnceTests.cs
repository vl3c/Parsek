using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A piece that comes off when the flown ship and a background ship break in the same instant
    /// (a collision) is recorded once (REC2-3 of PROJECT-REVIEW-2026-12-22). The background scan
    /// skips a piece whose decouple origin chain never reaches its parent (the focused rule), and
    /// the last check before a recording is made skips a piece the other side already recorded from
    /// the same separation, whichever side's window closes first. A stale BackgroundMap entry
    /// (a recording gone, another vessel, another time, another launch) does not count.
    /// </summary>
    [Collection("Sequential")]
    public class SeparationPieceRecordedOnceTests : IDisposable
    {
        private const uint ShipPid = 1u, StationPid = 7100u, PiecePid = 7201u;
        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;
        private readonly GameScenes originalScene;

        public SeparationPieceRecordedOnceTests()
        {
            originalScene = HighLogic.LoadedScene;
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RewindContext.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;
            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-rec23-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = originalScene;
            RecordingPaths.SaveRootOverrideForTesting = null;
            try { Directory.Delete(saveRoot, true); } catch { }
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RewindContext.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static RecordingTree Flight()
        {
            var tree = new RecordingTree
            {
                Id = "rec23", TreeName = "rec23", RootRecordingId = "ship", ActiveRecordingId = "ship",
            };
            tree.AddOrReplaceRecording(Leg("ship", ShipPid));
            tree.AddOrReplaceRecording(Leg("station", StationPid));
            tree.BackgroundMap[StationPid] = "station";
            return tree;
        }

        private static Recording Leg(string id, uint pid)
        {
            var rec = new Recording
            {
                RecordingId = id, TreeId = "rec23", VesselName = id, VesselPersistentId = pid,
                ExplicitStartUT = 100.0,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
            };
            rec.Points.Add(new TrajectoryPoint
            { ut = 100.0, altitude = 900.0, bodyName = "Kerbin", rotation = UnityEngine.Quaternion.identity });
            rec.Points.Add(new TrajectoryPoint
            { ut = 150.0, altitude = 900.0, bodyName = "Kerbin", rotation = UnityEngine.Quaternion.identity });
            return rec;
        }

        private static BackgroundRecorder StationRecorder(RecordingTree tree)
        {
            var bg = new BackgroundRecorder(tree);
            bg.InjectLoadedStateForTesting(StationPid, "station");
            return bg;
        }

        private static void FeedStationWindow(BackgroundRecorder bg, uint piecePid = PiecePid, bool controlled = false)
        {
            bg.FeedBackgroundSeparationWindowCore(
                StationPid, "station", 150.0, SegmentBoundaryLogic.BrokeOffSplitCause, piecePid, controlled,
                new ConfigNode("VESSEL"), new TrajectoryPoint { ut = 150.02, altitude = 900.0, bodyName = "Kerbin" });
        }

        /// <summary>The focused breakup's own emission of the piece (ProcessBreakupEvent's calls).</summary>
        private static Recording FocusedBreakupRecordsPiece(RecordingTree tree, uint piecePid = PiecePid,
            bool controlled = false)
        {
            var bp = new BranchPoint { Id = "focused-bp", UT = 150.0, Type = BranchPointType.Breakup };
            bp.ParentRecordingIds.Add("ship");
            tree.BranchPoints.Add(bp);
            Recording focused = ParsekFlight.CreateBreakupChildRecording(
                tree, bp, piecePid, null, !controlled, controlled ? "Unknown" : "Debris",
                fallbackSnapshot: new ConfigNode("VESSEL"), parentRecordingId: "ship");
            tree.BackgroundMap[piecePid] = focused.RecordingId;
            return focused;
        }

        private static ParsekFlight FlightHost(RecordingTree tree)
        {
            var flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            flight.activeTree = tree;
            flight.lastBranchUT = -1;
            flight.lastBranchVesselPids = new HashSet<uint>();
            flight.dockingInProgress = new HashSet<uint>();
            flight.pendingDockRouteEndpointSituation = -1;
            flight.crashCoalescer = new CrashCoalescer();
            return flight;
        }

        /// <summary>Save the flight and load it back through the code the game uses.</summary>
        private static RecordingTree SaveAndLoad(RecordingTree tree)
        {
            PendingTreeSlot.StashPendingTree(tree, PendingTreeState.Limbo);
            var saved = new ConfigNode("PARSEK");
            ParsekScenario.SaveTreeRecordings(saved);
            RecordingStore.ResetForTesting();
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            RecordingTree loaded = PendingTreeSlot.PendingTree;
            Assert.NotNull(loaded);
            Assert.NotSame(tree, loaded);
            return loaded;
        }

        /// <summary>Each piece has exactly one recording, linked to exactly one parent branch point.</summary>
        private static void AssertPieceRecordedOnce(RecordingTree tree, uint piecePid, string expectedParentBpId)
        {
            Recording piece = Assert.Single(tree.Recordings.Values, r => r.VesselPersistentId == piecePid);
            Assert.Equal(expectedParentBpId, piece.ParentBranchPointId);
            BranchPoint owner = Assert.Single(tree.BranchPoints, b => b.ChildRecordingIds.Contains(piece.RecordingId));
            Assert.Equal(expectedParentBpId, owner.Id);
        }

        // catches: the background window that closes after the focused breakup giving the same
        // piece a second recording (two ghosts, one recording never continued).
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void BackgroundWindowClosesAfterTheFocusedBreakup_PieceIsRecordedOnce_AcrossSaveAndLoad(bool controlled)
        {
            RecordingTree tree = Flight();
            BackgroundRecorder bg = StationRecorder(tree);
            FeedStationWindow(bg, controlled: controlled);
            Recording focused = FocusedBreakupRecordsPiece(tree, controlled: controlled);

            Assert.Equal(1, bg.TickBackgroundSeparationWindows(151.0));

            AssertPieceRecordedOnce(tree, PiecePid, "focused-bp");
            Assert.Equal(focused.RecordingId, tree.BackgroundMap[PiecePid]);
            // A headless controlled piece would also be dropped as dead on arrival after the
            // check; the line proves the check ran first.
            Assert.Contains(logLines, l => l.Contains("[BgRecorder]")
                && l.Contains("piece already recorded by the same separation") && l.Contains("pid=" + PiecePid));

            AssertPieceRecordedOnce(SaveAndLoad(tree), PiecePid, "focused-bp");
        }

        // The other order: the background window closes first and records the piece; the focused
        // breakup that also collected it (no origin known) then emits through the real
        // ProcessBreakupEvent and makes no second recording.
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public void FocusedBreakupEmitsAfterTheBackgroundWindow_PieceIsRecordedOnce_AcrossSaveAndLoad(
            bool mapEntry, bool controlled)
        {
            RecordingTree tree = Flight();
            BranchPoint bgBp;
            if (!controlled)
            {
                BackgroundRecorder bg = StationRecorder(tree);
                FeedStationWindow(bg);
                Assert.Equal(1, bg.TickBackgroundSeparationWindows(151.0));
                bgBp = Assert.Single(tree.BranchPoints);
            }
            else
            {
                // A headless controlled piece has no live vessel, so the window drops it as dead on
                // arrival; build the background record a live one gets (its branch point, child
                // recording and map entry), as RegisterBackgroundSeparationChildren writes them.
                bgBp = new BranchPoint { Id = "bg-bp", UT = 150.0, Type = BranchPointType.JointBreak };
                bgBp.ParentRecordingIds.Add("station");
                tree.BranchPoints.Add(bgBp);
                ParsekFlight.CreateBreakupChildRecording(tree, bgBp, PiecePid, null, false, "Unknown",
                    fallbackSnapshot: new ConfigNode("VESSEL"), parentRecordingId: "station");
            }
            Recording bgPiece = Assert.Single(tree.Recordings.Values, r => r.VesselPersistentId == PiecePid);
            // A live piece gets this map entry from the window (headless pieces are not live).
            if (mapEntry)
                tree.BackgroundMap[PiecePid] = bgPiece.RecordingId;

            ParsekFlight flight = FlightHost(tree);
            // The split-time snapshot a live piece gives the coalescer (a controlled piece with
            // none and no live vessel is skipped as dead on arrival before the check).
            flight.crashCoalescer.OnSplitEvent(150.0, PiecePid, controlled, "CRASH",
                preSnapshot: new ConfigNode("VESSEL"));
            BranchPoint focusedBp = flight.crashCoalescer.EmitNow();
            Assert.NotNull(focusedBp);
            flight.SplitBrancher.ProcessBreakupEvent(focusedBp);

            Assert.Contains(tree.BranchPoints, b => b.Id == focusedBp.Id);
            Assert.Empty(focusedBp.ChildRecordingIds);
            AssertPieceRecordedOnce(tree, PiecePid, bgBp.Id);
            string site = controlled ? "ProcessBreakupEvent controlled child" : "ProcessBreakupEvent debris";
            Assert.Contains(logLines, l => l.Contains("[Coalescer]")
                && l.Contains(site + ": piece already recorded by the same separation"));

            AssertPieceRecordedOnce(SaveAndLoad(tree), PiecePid, bgBp.Id);
        }

        // A stale BackgroundMap entry from earlier is not "already recorded": the piece gets its
        // own recording and the map entry is replaced. No piece ends with no recording.
        [Theory]
        [InlineData("missing")]
        [InlineData("other-time")]
        [InlineData("other-launch")]
        [InlineData("not-a-split-piece")]
        [InlineData("other-vessel")]
        public void StaleBackgroundMapEntry_DoesNotStopTheRecording(string kind)
        {
            RecordingTree tree = Flight();
            switch (kind)
            {
                case "missing":
                    tree.BackgroundMap[PiecePid] = "gone";
                    break;
                case "other-time":
                {
                    // An older piece of the same pid, ended long before this split.
                    Recording old = Leg("old-piece", PiecePid);
                    old.ParentBranchPointId = "old-bp";
                    old.ExplicitStartUT = 40.0;
                    old.Points.Clear();
                    old.Points.Add(new TrajectoryPoint { ut = 40.0, bodyName = "Kerbin" });
                    old.Points.Add(new TrajectoryPoint { ut = 60.0, bodyName = "Kerbin" });
                    tree.AddOrReplaceRecording(old);
                    tree.BackgroundMap[PiecePid] = old.RecordingId;
                    break;
                }
                case "other-launch":
                {
                    Recording other = Leg("other-launch-piece", PiecePid);
                    other.ParentBranchPointId = "focused-bp";
                    other.ExplicitStartUT = 150.0;
                    other.Points.Clear();
                    other.RecordedVesselGuid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
                    tree.AddOrReplaceRecording(other);
                    tree.BackgroundMap[PiecePid] = other.RecordingId;
                    break;
                }
                case "not-a-split-piece":
                {
                    Recording member = Leg("member", PiecePid);
                    member.ExplicitStartUT = 150.0;
                    member.Points.Clear();
                    tree.AddOrReplaceRecording(member);
                    tree.BackgroundMap[PiecePid] = member.RecordingId;
                    break;
                }
                case "other-vessel":
                {
                    // The entry points at another piece of this very split.
                    Recording sibling = Leg("sibling-piece", PiecePid + 1u);
                    sibling.ParentBranchPointId = "focused-bp";
                    sibling.ExplicitStartUT = 150.0;
                    sibling.Points.Clear();
                    tree.AddOrReplaceRecording(sibling);
                    tree.BackgroundMap[PiecePid] = sibling.RecordingId;
                    break;
                }
            }

            string stale;
            string found = SegmentBoundaryLogic.FindRecordingOfPieceFromThisSplit(
                tree, PiecePid, 150.0, "new-bp",
                kind == "other-launch" ? "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb" : null, out stale);
            Assert.Null(found);
            Assert.NotNull(stale);

            if (kind == "other-launch")
                return; // headless pieces have no live guid; the pure call above is the check.

            BackgroundRecorder bg = StationRecorder(tree);
            FeedStationWindow(bg);
            Assert.Equal(1, bg.TickBackgroundSeparationWindows(151.0));

            BranchPoint bgBp = Assert.Single(tree.BranchPoints);
            Recording made = Assert.Single(tree.Recordings.Values,
                r => r.VesselPersistentId == PiecePid && r.ParentBranchPointId == bgBp.Id);
            Assert.Contains(made.RecordingId, bgBp.ChildRecordingIds);
            Assert.Contains(logLines, l => l.Contains("[BgRecorder]") && l.Contains("stale BackgroundMap entry")
                && l.Contains("pid=" + PiecePid));
        }

        // A piece the focused breakup recorded while it was already destroyed has no map entry;
        // the tree search still finds it, so the background window makes no second row.
        [Fact]
        public void PieceDestroyedInTheWindow_RecordedByTheFocusedSide_IsNotRecordedAgain()
        {
            RecordingTree tree = Flight();
            BackgroundRecorder bg = StationRecorder(tree);
            FeedStationWindow(bg);
            Recording focused = FocusedBreakupRecordsPiece(tree);
            tree.BackgroundMap.Remove(PiecePid);
            Assert.Equal(TerminalState.Destroyed, focused.TerminalStateValue);

            bg.TickBackgroundSeparationWindows(151.0);

            AssertPieceRecordedOnce(tree, PiecePid, "focused-bp");
        }

        [Fact]
        public void FindRecordingOfPiece_MatchesOnlyThisSplitsOwnPiece()
        {
            RecordingTree tree = Flight();
            Recording focused = FocusedBreakupRecordsPiece(tree);
            focused.RecordedVesselGuid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

            Assert.Equal(focused.RecordingId, SegmentBoundaryLogic.FindRecordingOfPieceFromThisSplit(
                tree, PiecePid, 150.2, "bg-bp", null, out string stale));
            Assert.Null(stale);
            Assert.Equal(focused.RecordingId, SegmentBoundaryLogic.FindRecordingOfPieceFromThisSplit(
                tree, PiecePid, 150.2, "bg-bp", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", out stale));
            // The branch point that made it does not count itself.
            Assert.Null(SegmentBoundaryLogic.FindRecordingOfPieceFromThisSplit(
                tree, PiecePid, 150.0, "focused-bp", null, out stale));
            // Another time, another pid.
            Assert.Null(SegmentBoundaryLogic.FindRecordingOfPieceFromThisSplit(
                tree, PiecePid, 152.0, "bg-bp", null, out stale));
            Assert.Equal("mapped-recording-from-another-time", stale);
            Assert.Null(SegmentBoundaryLogic.FindRecordingOfPieceFromThisSplit(
                tree, 9999u, 150.0, "bg-bp", null, out stale));
            Assert.Null(stale);
            Assert.Null(SegmentBoundaryLogic.FindRecordingOfPieceFromThisSplit(null, PiecePid, 150.0, "bg-bp", null, out stale));
        }

        // The background scan's origin rule, the focused one: a piece whose recorded origin chain
        // reaches another vessel is left to that vessel; an unknown origin is kept.
        [Fact]
        public void BackgroundScan_SkipsAPieceThatCameOffAnotherVessel_KeepsUnknownAndOwn()
        {
            RecordingTree tree = Flight();
            var origins = new Dictionary<uint, uint>
            {
                { PiecePid, ShipPid },        // came off the flown ship
                { 7300u, StationPid },        // came off the station
                { 7301u, 7300u },             // came off a piece of the station
                { 7302u, 7201u },             // came off a piece of the flown ship
            };

            Assert.Equal(BackgroundRecorder.BackgroundSplitScanCandidate.ForeignOrigin,
                BackgroundRecorder.ClassifyBackgroundSplitScanCandidate(PiecePid, StationPid, null, tree, origins));
            Assert.Equal(BackgroundRecorder.BackgroundSplitScanCandidate.ForeignOrigin,
                BackgroundRecorder.ClassifyBackgroundSplitScanCandidate(7302u, StationPid, null, tree, origins));
            Assert.Equal(BackgroundRecorder.BackgroundSplitScanCandidate.Consider,
                BackgroundRecorder.ClassifyBackgroundSplitScanCandidate(7300u, StationPid, null, tree, origins));
            Assert.Equal(BackgroundRecorder.BackgroundSplitScanCandidate.Consider,
                BackgroundRecorder.ClassifyBackgroundSplitScanCandidate(7301u, StationPid, null, tree, origins));
            // Unknown origin: kept, as on the focused side.
            Assert.Equal(BackgroundRecorder.BackgroundSplitScanCandidate.Consider,
                BackgroundRecorder.ClassifyBackgroundSplitScanCandidate(7400u, StationPid, null, tree, origins));
            Assert.Equal(BackgroundRecorder.BackgroundSplitScanCandidate.Consider,
                BackgroundRecorder.ClassifyBackgroundSplitScanCandidate(PiecePid, StationPid, null, tree, null));
            // The plain skips.
            Assert.Equal(BackgroundRecorder.BackgroundSplitScanCandidate.Skip,
                BackgroundRecorder.ClassifyBackgroundSplitScanCandidate(StationPid, StationPid, null, tree, origins));
            Assert.Equal(BackgroundRecorder.BackgroundSplitScanCandidate.Skip,
                BackgroundRecorder.ClassifyBackgroundSplitScanCandidate(
                    7400u, StationPid, new HashSet<uint> { 7400u }, tree, origins));
            tree.BackgroundMap[7400u] = "station";
            Assert.Equal(BackgroundRecorder.BackgroundSplitScanCandidate.Skip,
                BackgroundRecorder.ClassifyBackgroundSplitScanCandidate(7400u, StationPid, null, tree, origins));
        }

        // Both recorders' creation sites run the last check before they make a recording.
        [Fact]
        public void EveryBreakupChildCreationSite_RunsTheAlreadyRecordedCheckFirst()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", ".."));
            string brancher = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(
                Path.Combine(root, "Source", "Parsek", "Controllers", "ParsekFlightSplitBrancher.cs")));
            string windows = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(
                Path.Combine(root, "Source", "Parsek", "Recording", "BackgroundRecorder.SeparationWindows.cs")));

            foreach (string text in new[] { brancher, windows })
            {
                int search = 0;
                int sites = 0;
                while (true)
                {
                    int create = text.IndexOf("ParsekFlight.CreateBreakupChildRecording(", search, StringComparison.Ordinal);
                    if (create < 0) break;
                    int loopStart = text.LastIndexOf("for (int i = 0;", create, StringComparison.Ordinal);
                    Assert.True(loopStart >= 0);
                    int check = text.IndexOf("IsPieceAlreadyRecordedBySameSplit(", loopStart, StringComparison.Ordinal);
                    Assert.True(check > loopStart && check < create,
                        "a CreateBreakupChildRecording site does not run IsPieceAlreadyRecordedBySameSplit first");
                    sites++;
                    search = create + 1;
                }
                Assert.True(sites >= 1);
            }
        }
    }
}
