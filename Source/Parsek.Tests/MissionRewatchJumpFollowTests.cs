using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A Profile jump follows the row's vessel (docs/dev/design-mission-rewatch.md 13.9; owner
    /// 2026-12-11): before the row's vessel separates the watch is on the vessel it separates from,
    /// at each separation it takes the row's side with the warp running; a jump started on another
    /// branch switches first and settles at 1x before the warp; [ or ] during any warp only drops
    /// time to 1x. The pure path and pick, the session's follow over the jump simulation of
    /// <see cref="MissionRewatchJumpTests"/>, and the seam's <c>vessel=</c>.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchJumpFollowTests : IDisposable
    {
        private static readonly float[] Rails = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };

        private readonly List<string> logLines = new List<string>();
        private int warpIndex;
        private double ut;
        private bool paused;
        private bool warpKey;
        private float realNow;
        private string watched;
        private bool refuseTransfers;
        private int refuseFirst;
        private readonly List<int> requests = new List<int>();
        private readonly List<Tuple<string, double, int>> transfers = new List<Tuple<string, double, int>>();
        private readonly List<RewatchMemberLine> lines;

        public MissionRewatchJumpFollowTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => { };
            RewatchSession.ResetForTesting();
            RewatchSession.InstallHooks();
            RewatchSession.RealtimeForTesting = () => realNow;
            RewatchSession.UniversalTimeForTesting = () => ut;
            RewatchSession.WarpRateIndexForTesting = () => warpIndex;
            RewatchSession.WarpRateForTesting = () => Rails[warpIndex];
            RewatchSession.PausedForTesting = () => paused;
            RewatchSession.WarpTo1xForTesting = () => warpIndex = 0;
            RewatchSession.WarpKeyPressedForTesting = () => warpKey;
            RewatchSession.WarpRatesForTesting = () => Rails;
            RewatchSession.FrameBoundRealSForTesting = () => 0.02;
            RewatchSession.SetWarpRateForTesting = (i, instant) =>
            {
                requests.Add(i);
                warpIndex = i;
            };
            RewatchSession.JumpSeamsForTesting = () => new List<double>();
            RewatchSession.WatchedRecordingIdForTesting = () => watched;
            RewatchSession.NextShipRowsForTesting = () => new List<RewatchNextShipCandidate>();
            RewatchSession.WatchedBodyForTesting = () => "Kerbin";
            lines = Lines();
            RewatchSession.WatchedLineEndForTesting = (tree, rec) => new RewatchLineEnd
            {
                EndUT = double.NaN, ExplosionUT = double.NaN, Why = "test", MemberLines = lines,
                LineId = RewatchJumpRows.FindMemberLine(lines, rec)?.LineId,
            };
            RewatchSession.JumpFollowTransferForTesting = id =>
            {
                transfers.Add(Tuple.Create(id, ut, warpIndex));
                if (refuseTransfers)
                    return false;
                if (refuseFirst > 0)
                {
                    refuseFirst--;
                    return false;
                }
                watched = id;
                return true;
            };
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RewatchSession.ResetForTesting();
        }

        // The upper stage R (two chain pieces, a seam at the split), the booster B and a probe C,
        // both separating from R at UT 1060.
        private static List<RewatchMemberLine> Lines()
        {
            var r = Line("L-R", null, 1000.0, 2000.0, Piece("rec-r1", 1000.0, 1060.0), Piece("rec-r2", 1060.0, 2000.0));
            var b = Line("L-B", "L-R", 1060.0, 5300.0, Piece("rec-b", 1060.0, 5300.0));
            var c = Line("L-C", "L-R", 1060.0, 3000.0, Piece("rec-c", 1060.0, 3000.0));
            return new List<RewatchMemberLine> { r, b, c };
        }

        private static RewatchMemberLine Line(string id, string parent, double start, double end,
            params RewatchMemberPiece[] pieces)
        {
            var l = new RewatchMemberLine { LineId = id, Name = id, ParentLineId = parent, StartUT = start, EndUT = end };
            foreach (RewatchMemberPiece p in pieces)
            {
                l.Pieces.Add(p);
                l.RecordingIds.Add(p.RecordingId);
            }
            return l;
        }

        private static RewatchMemberPiece Piece(string id, double start, double end)
        {
            return new RewatchMemberPiece { RecordingId = id, StartUT = start, EndUT = end };
        }

        private void Watching()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "tree-1", "rec-r1");
            RewatchSession.SetOverlayFactsForTesting("GS1", 1000.0);
        }

        private void Frame(double frameSeconds = 0.02)
        {
            RewatchSession.Tick();
            if (!paused)
                ut += Rails[warpIndex] * frameSeconds;
            realNow += (float)frameSeconds;
        }

        private static RewatchJumpRequest BoosterRow()
        {
            return new RewatchJumpRequest
            {
                RowKey = "touch-b", Label = "Touchdown", RowUT = 5200.0, TargetUT = 5170.0, LeadSeconds = 30.0,
                Source = "profile", LineId = "L-B",
            };
        }

        private bool Logged(string fragment) => logLines.Any(l => l.Contains("[Rewatch]") && l.Contains(fragment));

        // ------------------------------------------------------------------ the pure path and pick

        // catches: a path walked leaf-first, or a missing parent ending the walk.
        [Fact]
        public void PathTo_RootFirst_UnknownEmpty_CycleStops()
        {
            Assert.Equal(new[] { "L-R", "L-B" }, RewatchJumpFollow.PathTo(lines, "L-B").Select(l => l.LineId).ToArray());
            Assert.Equal(new[] { "L-R" }, RewatchJumpFollow.PathTo(lines, "L-R").Select(l => l.LineId).ToArray());
            Assert.Empty(RewatchJumpFollow.PathTo(lines, "L-X"));
            Assert.Empty(RewatchJumpFollow.PathTo(null, "L-B"));
            var a = Line("A", "B", 0, 1, Piece("a", 0, 1));
            var b = Line("B", "A", 0, 1, Piece("b", 0, 1));
            Assert.Equal(2, RewatchJumpFollow.PathTo(new List<RewatchMemberLine> { a, b }, "A").Count);
        }

        // catches: the watch moved to the booster before it exists, or kept on the stage after it.
        [Fact]
        public void Resolve_AncestorBeforeSplit_TargetAfter_UpcomingNamed()
        {
            RewatchFollowPick before = RewatchJumpFollow.Resolve(lines, "L-B", 1030.0);
            Assert.True(before.Known);
            Assert.Equal("L-R", before.LineId);
            Assert.Equal("rec-r1", before.RecordingId);
            Assert.False(before.OnTargetLine);
            Assert.Equal(RewatchJumpFollow.WhyAncestor, before.Why);
            Assert.Equal("rec-b", before.UpcomingRecordingId);
            Assert.Equal(1060.0, before.TargetStartUT);
            Assert.Equal(0, before.PathIndex);
            Assert.Equal(2, before.PathLength);

            RewatchFollowPick after = RewatchJumpFollow.Resolve(lines, "L-B", 1100.0);
            Assert.Equal("L-B", after.LineId);
            Assert.Equal("rec-b", after.RecordingId);
            Assert.True(after.OnTargetLine);
            Assert.Null(after.UpcomingRecordingId);
            Assert.Equal(RewatchJumpFollow.WhyTargetLine, after.Why);

            // The root line's own pieces: the later chain piece after the seam.
            Assert.Equal("rec-r2", RewatchJumpFollow.Resolve(lines, "L-R", 1500.0).RecordingId);

            Assert.False(RewatchJumpFollow.Resolve(lines, null, 1100.0).Known);
            Assert.Equal(RewatchJumpFollow.WhyNoTargetLine, RewatchJumpFollow.Resolve(lines, "", 1100.0).Why);
            Assert.Equal(RewatchJumpFollow.WhyTargetNotMember, RewatchJumpFollow.Resolve(lines, "L-X", 1100.0).Why);
        }

        // catches: a docked or boarded gap handed over to the ended piece (refused, then given up).
        [Fact]
        public void Resolve_GapBetweenPieces_IsInGap_AndWaits()
        {
            var gap = new List<RewatchMemberLine>
            {
                Line("L-R", null, 0.0, 900.0, Piece("r", 0.0, 900.0)),
                Line("L-G", "L-R", 100.0, 900.0, Piece("g1", 100.0, 200.0), Piece("g2", 500.0, 900.0)),
            };
            RewatchFollowPick inGap = RewatchJumpFollow.Resolve(gap, "L-G", 300.0);
            Assert.True(inGap.InGap);
            Assert.Equal("g1", inGap.RecordingId);
            Assert.Equal(RewatchFollowStep.Wait, RewatchJumpFollow.DecideTick(inGap, "L-R", true, 300.0, double.NaN, false, double.NaN, 0));
            Assert.False(RewatchJumpFollow.StartNeedsSettle(inGap, "L-R"));
            RewatchFollowPick later = RewatchJumpFollow.Resolve(gap, "L-G", 600.0);
            Assert.False(later.InGap);
            Assert.Equal("g2", later.RecordingId);
        }

        // catches: the tick order (keep on the line, wait for a rekey, give up only after the
        // arrival, retries while the jump runs).
        [Fact]
        public void DecideTick_Table()
        {
            RewatchFollowPick target = RewatchJumpFollow.Resolve(lines, "L-B", 1100.0);
            RewatchFollowPick ancestor = RewatchJumpFollow.Resolve(lines, "L-B", 1030.0);
            Assert.Equal(RewatchFollowStep.GiveUp,
                RewatchJumpFollow.DecideTick(default(RewatchFollowPick), "L-R", true, 1100.0, double.NaN, false, double.NaN, 0));
            Assert.Equal(RewatchFollowStep.Keep, RewatchJumpFollow.DecideTick(target, "L-B", true, 1100.0, double.NaN, false, double.NaN, 0));
            Assert.Equal(RewatchFollowStep.Done, RewatchJumpFollow.DecideTick(target, "L-B", false, 5170.0, double.NaN, false, double.NaN, 0));
            Assert.Equal(RewatchFollowStep.Keep, RewatchJumpFollow.DecideTick(ancestor, "L-R", false, 1030.0, double.NaN, false, double.NaN, 0));
            Assert.Equal(RewatchFollowStep.Transfer, RewatchJumpFollow.DecideTick(target, "L-R", true, 1100.0, double.NaN, false, double.NaN, 0));
            Assert.Equal(RewatchFollowStep.Wait, RewatchJumpFollow.DecideTick(target, "L-R", true, 1100.0, double.NaN, true, double.NaN, 0));
            // While the jump runs a refused hand-over is tried again the next Update (at 100x half
            // a real second is 50 game seconds); after the arrival every 0.5 real s.
            Assert.Equal(RewatchFollowStep.Transfer, RewatchJumpFollow.DecideTick(target, "L-R", true, 1100.0, double.NaN, false, 0.01, 1));
            Assert.Equal(RewatchFollowStep.Wait, RewatchJumpFollow.DecideTick(target, "L-R", false, 1061.0, double.NaN, false, 0.1, 1));
            // While the jump runs a refusal is tried again, never given up.
            Assert.Equal(RewatchFollowStep.Transfer, RewatchJumpFollow.DecideTick(target, "L-R", true, 1100.0, double.NaN, false, 1.0, 9));
            // After the arrival: three refusals, or 10 s past the later of the arrival and the split.
            Assert.Equal(RewatchFollowStep.GiveUp, RewatchJumpFollow.DecideTick(target, "L-R", false, 1061.0, double.NaN, false, 1.0, 3));
            Assert.Equal(RewatchFollowStep.Transfer,
                RewatchJumpFollow.DecideTick(target, "L-R", false, 5175.0, 5170.0, false, 1.0, 0));
            Assert.Equal(RewatchFollowStep.GiveUp,
                RewatchJumpFollow.DecideTick(target, "L-R", false, 5181.0, 5170.0, false, 1.0, 0));
            Assert.Equal(RewatchFollowStep.GiveUp,
                RewatchJumpFollow.DecideTick(target, "L-R", false, 1071.0, double.NaN, false, 1.0, 0));
        }

        // catches: a settle on a jump that starts on the row's own lineage, or none on another branch.
        [Fact]
        public void StartNeedsSettle_SettleHolds_CycleKey()
        {
            RewatchFollowPick target = RewatchJumpFollow.Resolve(lines, "L-B", 1100.0);
            Assert.True(RewatchJumpFollow.StartNeedsSettle(target, "L-C"));
            Assert.True(RewatchJumpFollow.StartNeedsSettle(target, null));
            Assert.False(RewatchJumpFollow.StartNeedsSettle(target, "L-B"));
            Assert.False(RewatchJumpFollow.StartNeedsSettle(default(RewatchFollowPick), "L-C"));

            Assert.True(RewatchJumpFollow.SettleHolds(double.NaN, 1.0));
            Assert.True(RewatchJumpFollow.SettleHolds(2.9, 5.0));
            Assert.False(RewatchJumpFollow.SettleHolds(3.0, 5.0));
            Assert.False(RewatchJumpFollow.SettleHolds(double.NaN, RewatchJumpFollow.SettleDeadlineRealSeconds));

            Assert.True(RewatchJumpFollow.CycleKeyDropsToRealTime(true, 5f, false));
            Assert.True(RewatchJumpFollow.CycleKeyDropsToRealTime(true, 1f, true));
            Assert.False(RewatchJumpFollow.CycleKeyDropsToRealTime(true, 1f, false));
            Assert.False(RewatchJumpFollow.CycleKeyDropsToRealTime(false, 100f, true));
        }

        // catches: a hidden or bridged parent breaking the lineage, or pieces without spans.
        [Fact]
        public void CollectMemberLines_ParentThroughHiddenAndBridged_PiecesCarrySpans()
        {
            var profile = new MissionProfile();
            var root = new MissionProfileLine { LineId = "L-root", StartUT = 10.0, EndUT = 100.0 };
            root.Pieces.Add(new Recording { RecordingId = "r1" });
            var bridge = new MissionProfileLine { LineId = "L-bridge", ParentLineId = "L-root", MergedIntoLineId = "L-fork" };
            var fork = new MissionProfileLine { LineId = "L-fork", ParentLineId = "L-root", StartUT = 20.0 };
            fork.Pieces.Add(new Recording { RecordingId = "rf" });
            var hidden = new MissionProfileLine { LineId = "L-hidden", ParentLineId = "L-root", Hidden = true };
            var underHidden = new MissionProfileLine { LineId = "L-under-hidden", ParentLineId = "L-hidden", StartUT = 30.0 };
            underHidden.Pieces.Add(new Recording { RecordingId = "ruh" });
            var underBridge = new MissionProfileLine { LineId = "L-under-bridge", ParentLineId = "L-bridge", StartUT = 40.0 };
            underBridge.Pieces.Add(new Recording { RecordingId = "rub" });
            hidden.Children.Add(underHidden);
            bridge.Children.Add(underBridge);
            root.Children.Add(fork);
            root.Children.Add(bridge);
            root.Children.Add(hidden);
            profile.Lines.Add(root);

            List<RewatchMemberLine> m = RewatchJumpRows.CollectMemberLines(profile);
            Assert.Null(m.Single(l => l.LineId == "L-root").ParentLineId);
            Assert.Equal("L-root", m.Single(l => l.LineId == "L-fork").ParentLineId);
            Assert.Equal("L-root", m.Single(l => l.LineId == "L-under-hidden").ParentLineId);
            Assert.Equal("L-fork", m.Single(l => l.LineId == "L-under-bridge").ParentLineId);
            Assert.Single(m.Single(l => l.LineId == "L-fork").Pieces);
            Assert.Equal("rf", m.Single(l => l.LineId == "L-fork").Pieces[0].RecordingId);
        }

        // The owner's Mun flight (2026-12-14): the ship M, its lander L (undocks at 2000, docks back
        // at 3000) and the kerbal J (leaves L at 2100, boards it again at 2400).
        private static List<RewatchMemberLine> MunLines()
        {
            var m = Line("L-M", null, 1000.0, 9000.0, Piece("rec-m1", 1000.0, 3000.0), Piece("rec-m2", 3000.0, 9000.0));
            var l = Line("L-L", "L-M", 2000.0, 3000.0, Piece("rec-l1", 2000.0, 2500.0), Piece("rec-l2", 2500.0, 3000.0));
            l.MergesIntoLineId = "L-M";
            l.MergeUT = 3000.0;
            var j = Line("L-J", "L-L", 2100.0, 2400.0, Piece("rec-j", 2100.0, 2400.0));
            j.MergesIntoLineId = "L-L";
            j.MergeUT = 2400.0;
            var c = Line("L-C2", "L-M", 2050.0, 2600.0, Piece("rec-c2", 2050.0, 2600.0));
            return new List<RewatchMemberLine> { m, l, j, c };
        }

        // catches: a jump from the kerbal on the surface switching at once to the ship in orbit
        // (owner, 2026-12-14: "expected was to follow the lander ... docking is a natural place where
        // the camera can transition"), or a ride kept past the dock, or one taken when the dock comes
        // after the row's moment or never.
        [Fact]
        public void Resolve_RidesTheBoardAndTheDock_ThenThePath()
        {
            List<RewatchMemberLine> mun = MunLines();
            List<double> joins;
            List<RewatchMemberLine> chain = RewatchJumpFollow.RideChain(mun, "L-M", "L-J", 8000.0, out joins);
            Assert.Equal("L-J>L-L@2400.0>L-M@3000.0", RewatchJumpFollow.FormatRide(chain, joins));

            RewatchFollowPick p = RewatchJumpFollow.Resolve(mun, "L-M", 2200.0, "L-J", 8000.0);
            Assert.True(p.Known && p.Riding);
            Assert.Equal("L-J", p.LineId);
            Assert.Equal("rec-j", p.RecordingId);
            Assert.Equal(RewatchJumpFollow.WhyRide, p.Why);
            Assert.Equal("rec-l1", p.UpcomingRecordingId);
            Assert.False(p.OnTargetLine);

            p = RewatchJumpFollow.Resolve(mun, "L-M", 2450.0, "L-J", 8000.0);
            Assert.Equal("L-L", p.LineId);
            Assert.Equal("rec-l1", p.RecordingId);
            Assert.Equal("rec-m2", p.UpcomingRecordingId);
            p = RewatchJumpFollow.Resolve(mun, "L-M", 2700.0, "L-J", 8000.0);
            Assert.Equal("rec-l2", p.RecordingId);

            p = RewatchJumpFollow.Resolve(mun, "L-M", 3000.0, "L-J", 8000.0);
            Assert.False(p.Riding);
            Assert.True(p.OnTargetLine);
            Assert.Equal("rec-m2", p.RecordingId);

            // The dock after the row's moment, a vessel that never joins, a watch already on the path.
            Assert.Equal("L-M", RewatchJumpFollow.Resolve(mun, "L-M", 2200.0, "L-J", 2900.0).LineId);
            Assert.Empty(RewatchJumpFollow.RideChain(mun, "L-M", "L-J", 2900.0, out joins));
            Assert.Equal("L-M", RewatchJumpFollow.Resolve(mun, "L-M", 2200.0, "L-C2", 8000.0).LineId);
            Assert.Empty(RewatchJumpFollow.RideChain(mun, "L-M", "L-M", 8000.0, out joins));
            Assert.Equal("L-M", RewatchJumpFollow.Resolve(mun, "L-M", 2200.0, null, 8000.0).LineId);
            // A row on the lander from the kerbal rides only to the board.
            p = RewatchJumpFollow.Resolve(mun, "L-L", 2200.0, "L-J", 2800.0);
            Assert.True(p.Riding);
            Assert.Equal("L-J", p.LineId);
            Assert.True(RewatchJumpFollow.Resolve(mun, "L-L", 2450.0, "L-J", 2800.0).OnTargetLine);
        }

        // catches: a join read off the dock's other parent (the ship's own piece ends Docked too),
        // a board missed, a join named for a line that does not continue the vessel, or a dock
        // missed because the merged vessel's piece also sits on the docking line.
        [Fact]
        public void CollectMemberLines_DockAndBoard_NameTheLineJoined()
        {
            var profile = new MissionProfile();
            var m = new MissionProfileLine { LineId = "L-M", StartUT = 1000.0, EndUT = 9000.0 };
            m.Pieces.Add(new Recording { RecordingId = "m1", VesselPersistentId = 101u, ExplicitStartUT = 1000.0, ExplicitEndUT = 3000.0,
                TerminalStateValue = TerminalState.Docked, ChildBranchPointId = "bp-dock" });
            m.Pieces.Add(new Recording { RecordingId = "m2", VesselPersistentId = 101u, ExplicitStartUT = 3000.0, ExplicitEndUT = 9000.0,
                ParentBranchPointId = "bp-dock" });
            var l = new MissionProfileLine { LineId = "L-L", ParentLineId = "L-M", StartUT = 2000.0, EndUT = 3000.0 };
            l.Pieces.Add(new Recording { RecordingId = "l1", VesselPersistentId = 202u, ExplicitStartUT = 2000.0, ExplicitEndUT = 2400.0,
                ChildBranchPointId = "bp-eva" });
            l.Pieces.Add(new Recording { RecordingId = "l2", VesselPersistentId = 202u, ExplicitStartUT = 2400.0, ExplicitEndUT = 3000.0,
                ParentBranchPointId = "bp-board", TerminalStateValue = TerminalState.Docked, ChildBranchPointId = "bp-dock" });
            // The merged vessel's piece sits on the lander's line too, after its dock, as the profile
            // builds the owner's Mun 9 lander line: the dock still joins the ship's line.
            l.Pieces.Add(new Recording { RecordingId = "m2", VesselPersistentId = 101u, ExplicitStartUT = 3000.0, ExplicitEndUT = 9000.0,
                ParentBranchPointId = "bp-dock" });
            var j = new MissionProfileLine { LineId = "L-J", ParentLineId = "L-L", StartUT = 2100.0, EndUT = 2390.0 };
            j.Pieces.Add(new Recording { RecordingId = "j", VesselPersistentId = 303u, ExplicitStartUT = 2100.0, ExplicitEndUT = 2390.0,
                ParentBranchPointId = "bp-eva", TerminalStateValue = TerminalState.Boarded, ChildBranchPointId = "bp-board" });
            var d = new MissionProfileLine { LineId = "L-D", ParentLineId = "L-M", StartUT = 1500.0, EndUT = 1600.0 };
            d.Pieces.Add(new Recording { RecordingId = "d", ExplicitStartUT = 1500.0, ExplicitEndUT = 1600.0,
                TerminalStateValue = TerminalState.Destroyed });
            l.Children.Add(j);
            m.Children.Add(l);
            m.Children.Add(d);
            profile.Lines.Add(m);

            List<RewatchMemberLine> lines = RewatchJumpRows.CollectMemberLines(profile);
            RewatchMemberLine mm = lines.Single(x => x.LineId == "L-M");
            RewatchMemberLine ll = lines.Single(x => x.LineId == "L-L");
            RewatchMemberLine jj = lines.Single(x => x.LineId == "L-J");
            Assert.Null(mm.MergesIntoLineId);
            Assert.Equal("L-M", ll.MergesIntoLineId);
            Assert.Equal(3000.0, ll.MergeUT);
            Assert.Equal("L-L", jj.MergesIntoLineId);
            Assert.Equal(2390.0, jj.MergeUT);
            Assert.Null(lines.Single(x => x.LineId == "L-D").MergesIntoLineId);
        }

        // catches: another mission's row carrying a line the follow would chase.
        [Fact]
        public void BuildRequest_CarriesTheRowLine_NotAnotherMissions()
        {
            var rows = new List<MissionProfileRow>
            {
                new MissionProfileRow { Key = "a", Kind = MissionProfileRowKind.Event, UT = 100.0, LineId = "L-B",
                    EventKind = ProfileEventKind.Touchdown, Element = "a" },
                new MissionProfileRow { Key = "b", Kind = MissionProfileRowKind.Event, UT = 200.0, LineId = "L-P",
                    EventKind = ProfileEventKind.Touchdown, Element = "b", IsOtherMission = true },
            };
            Assert.Equal("L-B", RewatchJumpRows.BuildRequest(rows, rows[0], "profile").LineId);
            Assert.Null(RewatchJumpRows.BuildRequest(rows, rows[1], "profile").LineId);
        }

        // ------------------------------------------------------------------ the session

        // catches: the watch staying on the upper stage through the split (the gap V named), or
        // the switch dropping the warp.
        [Fact]
        public void Jump_FollowsTheRowSideAtTheSplit_WarpKept_DoneAfterArrival()
        {
            Watching();
            ut = 1000.0;
            watched = "rec-r1";
            Assert.Null(RewatchSession.RequestJump(BoosterRow()));
            for (int f = 0; f < 200000 && RewatchSession.LastJumpOutcome != RewatchJumpOutcome.Arrived; f++)
                Frame();
            Assert.Equal(RewatchJumpOutcome.Arrived, RewatchSession.LastJumpOutcome);
            Assert.True(Logged("Jump follow start row=touch-b line=L-B path=L-R@1000.0>L-B@1060.0"));
            Assert.True(Logged("settle=none"));
            Tuple<string, double, int> t = transfers.Single();
            Assert.Equal("rec-b", t.Item1);
            Assert.True(t.Item2 >= 1060.0 - RewatchJumpFollow.StartEpsilonSeconds && t.Item2 < 1200.0, "switched at " + t.Item2);
            Assert.True(t.Item3 > 0, "the switch ran under warp");
            Assert.True(Logged("Jump follow switch to=rec-b line=L-B from=rec-r1 fromLine=L-R why=target-line"));
            Assert.Equal("rec-b", watched);
            Frame();
            Assert.True(Logged("Jump follow done row=touch-b line=L-B watched=rec-b"));
            Assert.False(RewatchSession.followActive);
            Assert.Equal(1, RewatchSession.followTransfersVisit);
        }

        // catches: a refused hand-over at the split retried only every 0.5 real s, which at 100x
        // left the watch on the old ship for ~50 game s (MRW-10's first flight: 21 game s), or one
        // refusal line per frame.
        [Fact]
        public void Jump_RefusedAtTheSplit_RetriesNextUpdate_LogsOnce()
        {
            Watching();
            ut = 1000.0;
            watched = "rec-r1";
            refuseFirst = 4;
            Assert.Null(RewatchSession.RequestJump(BoosterRow()));
            for (int f = 0; f < 200000 && RewatchSession.LastJumpOutcome != RewatchJumpOutcome.Arrived; f++)
                Frame();
            Assert.Equal(5, transfers.Count);
            // Five consecutive Updates (0.02 real s each): the last refused one and the switch
            // are 0.1 real s apart, never half a second.
            double firstUT = transfers[0].Item2, switchUT = transfers[4].Item2;
            Assert.True(switchUT - firstUT < 0.1 * Rails[transfers[4].Item3] + 1e-6, "switch " + switchUT + " after " + firstUT);
            Assert.Equal(1, logLines.Count(l => l.Contains("Jump follow switch refused to=rec-b")));
            Assert.True(Logged("tried again the next update"));
            Assert.True(Logged("Jump follow switch to=rec-b line=L-B"));
            Assert.Equal("rec-b", watched);
        }

        // catches: the warp starting before the switch and the settle (owner, 2026-12-11), or a
        // settle that runs at the player's warp.
        [Fact]
        public void Jump_FromAnotherBranch_SwitchesThenSettles3sAt1x_ThenWarps()
        {
            Watching();
            ut = 1200.0;
            watched = "rec-c";
            warpIndex = 3;
            Assert.Null(RewatchSession.RequestJump(BoosterRow()));
            Frame();
            Assert.Equal(0, warpIndex);
            Assert.True(Logged("settle=switch-first-then-3s-at-1x"));
            Frame();
            Assert.Equal("rec-b", transfers.Single().Item1);
            requests.Clear();
            int raisedAt = -1;
            float start = realNow;
            for (int f = 0; f < 1000 && raisedAt < 0; f++)
            {
                Frame();
                if (warpIndex > 0)
                    raisedAt = f;
            }
            Assert.True(raisedAt > 0);
            float waited = realNow - start;
            Assert.True(waited >= 2.9f && waited < 3.5f, "settled " + waited);
            Assert.True(Logged("Jump follow settle start watched=rec-b line=L-B"));
            Assert.True(Logged("Jump follow settled watched=rec-b"));
            Assert.Equal(RewatchJumpOutcome.Running, RewatchSession.LastJumpOutcome);
        }

        // catches: the owner's jump from the kerbal on the Mun to the ship's parachutes switching
        // at once to the ship in orbit (2026-12-14) instead of riding the board and the dock.
        [Fact]
        public void Jump_FromTheKerbal_RidesTheBoardAndTheDock_UnderWarp()
        {
            lines.Clear();
            lines.AddRange(MunLines());
            Watching();
            ut = 2200.0;
            watched = "rec-j";
            var row = new RewatchJumpRequest
            {
                RowKey = "chutes", Label = "Parachutes deployed", RowUT = 8000.0, TargetUT = 7990.0, LeadSeconds = 10.0,
                Source = "profile", LineId = "L-M",
            };
            Assert.Null(RewatchSession.RequestJump(row));
            for (int f = 0; f < 400000 && RewatchSession.LastJumpOutcome != RewatchJumpOutcome.Arrived; f++)
                Frame();
            Assert.Equal(RewatchJumpOutcome.Arrived, RewatchSession.LastJumpOutcome);
            string start = logLines.FirstOrDefault(l => l.Contains("Jump follow start")) ?? "(none)";
            Assert.True(start.Contains("why=ride-to-join ride=L-J>L-L@2400.0>L-M@3000.0 rideFrom=L-J joins=L-L>L-M@3000.0,L-J>L-L@2400.0 settle=none"), string.Join("\n", logLines.Where(l => l.Contains("Jump"))));
            Assert.Equal(2, transfers.Count);
            Assert.Equal("rec-l1", transfers[0].Item1);
            Assert.True(transfers[0].Item2 >= 2400.0 && transfers[0].Item2 < 2500.0, "board at " + transfers[0].Item2);
            Assert.Equal("rec-m2", transfers[1].Item1);
            Assert.True(transfers[1].Item2 >= 3000.0 && transfers[1].Item2 < 3200.0, "dock at " + transfers[1].Item2);
            Assert.True(Logged("Jump follow switch to=rec-l1 line=L-L from=rec-j fromLine=L-J why=ride-to-join"));
            Assert.True(Logged("Jump follow switch to=rec-m2 line=L-M from=rec-l1 fromLine=L-L why=target-line"));
            Frame();
            Assert.True(Logged("Jump follow done row=chutes line=L-M watched=rec-m2"));
        }

        // catches: a pause eating the settle, or a warp key during the settle silently adopted.
        [Fact]
        public void Settle_PauseDoesNotCount_WarpKeyCancels()
        {
            Watching();
            ut = 1200.0;
            watched = "rec-c";
            Assert.Null(RewatchSession.RequestJump(BoosterRow()));
            Frame();
            Frame();
            paused = true;
            for (int f = 0; f < 250; f++)
                Frame();
            Assert.Equal(0, warpIndex);
            Assert.True(RewatchSession.followActive);
            paused = false;
            warpKey = true;
            Frame();
            Assert.Equal(RewatchJumpOutcome.Cancelled, RewatchSession.LastJumpOutcome);
            Assert.True(Logged("Jump cancelled reason=warp-key"));
            Assert.False(RewatchSession.followActive);
        }

        // catches: a settle held forever when the switch never takes (the deadline).
        [Fact]
        public void Settle_SwitchNeverTakes_DeadlineStartsTheWarp()
        {
            Watching();
            ut = 1200.0;
            watched = "rec-c";
            refuseTransfers = true;
            Assert.Null(RewatchSession.RequestJump(BoosterRow()));
            for (int f = 0; f < 1000 && warpIndex == 0; f++)
                Frame();
            Assert.True(warpIndex > 0);
            Assert.True(Logged("(deadline): the warp starts"));
            Assert.True(transfers.Count > 3, "kept trying while the jump runs: " + transfers.Count);
            Assert.True(RewatchSession.followActive);
        }

        // catches: [ ] stepping at warp (owner card 2026-12-11), or a second press refused at 1x.
        [Fact]
        public void CycleKey_DuringJump_StopsAt1x_NextPressSteps()
        {
            Watching();
            ut = 1000.0;
            watched = "rec-r1";
            Assert.Null(RewatchSession.RequestJump(BoosterRow()));
            for (int f = 0; f < 500 && warpIndex == 0; f++)
                Frame();
            Assert.True(warpIndex > 0);
            Assert.True(RewatchSession.TryDropToRealTimeForCycleKey("]"));
            Frame();
            Assert.Equal(RewatchJumpOutcome.Cancelled, RewatchSession.LastJumpOutcome);
            Assert.Equal(0, warpIndex);
            Assert.True(Logged("Jump cancelled reason=cycle-key"));
            Assert.False(RewatchSession.followActive);
            Assert.False(RewatchSession.TryDropToRealTimeForCycleKey("]"));
        }

        // catches: a [ ] press on a still-queued jump dropped silently, a follow an earlier
        // jump left active running on.
        [Fact]
        public void CycleKey_OnAQueuedJump_CancelsBeforeStart_AndDropsTheFollow()
        {
            Watching();
            ut = 1000.0;
            watched = "rec-r1";
            Assert.Null(RewatchSession.RequestJump(BoosterRow()));
            // The key before the next Update: the press is still queued, not running.
            Assert.True(RewatchSession.TryDropToRealTimeForCycleKey("["));
            for (int f = 0; f < 50; f++)
                Frame();
            Assert.True(Logged("Jump cancelled before it started reason=cycle-key"));
            Assert.Equal("cycle-key", RewatchSession.LastJumpCancelReason);
            Assert.False(RewatchSession.followActive);
            Assert.Equal(0, warpIndex);
            Assert.Equal("rec-r1", watched);
        }

        // catches: the player's own warp kept through a [ ] step.
        [Fact]
        public void CycleKey_PlayerWarp_DropsTo1x_NotWatching_Ignored()
        {
            Watching();
            warpIndex = 4;
            Assert.True(RewatchSession.TryDropToRealTimeForCycleKey("["));
            Assert.Equal(0, warpIndex);
            Assert.True(Logged("Cycle key [ during warp rate=100 rateIndex=4 jump=none: time to 1x"));
            Assert.False(RewatchSession.TryDropToRealTimeForCycleKey("["));
            RewatchSession.SetStateForTesting(RewatchState.Ending, "tree-1", "rec-r1");
            warpIndex = 2;
            Assert.False(RewatchSession.TryDropToRealTimeForCycleKey("["));
        }

        // catches: the follow overriding the player's own step, or a plain-UT jump chasing a line.
        [Fact]
        public void PlayerStep_DropsTheFollow_PlainUtJumpHasNone()
        {
            Watching();
            ut = 1000.0;
            watched = "rec-r1";
            Assert.Null(RewatchSession.RequestJump(BoosterRow()));
            Frame();
            Assert.True(RewatchSession.followActive);
            RewatchSession.NotePlayerMemberStep();
            Assert.False(RewatchSession.followActive);
            Assert.True(Logged("Jump follow dropped why=player-step"));

            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest
            {
                RowKey = null, Label = "UT 3000.0", RowUT = 3000.0, TargetUT = 3000.0, Source = "seam",
            }));
            Frame();
            Assert.False(RewatchSession.followActive);
        }

        // catches: the next split's ghost hidden at high warp, so the switch is refused.
        [Fact]
        public void WarpExempt_ThePickAndTheNextSplitsSide()
        {
            Watching();
            ut = 1000.0;
            watched = "rec-r1";
            Assert.Null(RewatchSession.RequestJump(BoosterRow()));
            Frame();
            Assert.True(RewatchSession.IsJumpFollowWarpExempt("rec-b"));
            // The playback policy reads it through the hook the session installs.
            Assert.True(RewatchHooks.CallIsJumpFollowWarpExempt("rec-b"));
            Assert.False(RewatchHooks.CallIsJumpFollowWarpExempt("rec-c"));
            Assert.False(RewatchSession.IsJumpFollowWarpExempt("rec-r1"));
            Assert.False(RewatchSession.IsJumpFollowWarpExempt("rec-c"));
            Assert.False(RewatchSession.IsJumpFollowWarpExempt(null));
        }

        // catches: the visit ending because the ancestor's ghost ended before the row's line was reached.
        [Fact]
        public void MissionEnd_HeldWhileTheFollowMoves_ReleasedWhenItStopsShort()
        {
            // The ship is over at the separation and the booster's ghost is not there yet.
            lines[0].Pieces.RemoveAt(1);
            lines[0].RecordingIds.RemoveAt(1);
            lines[0].EndUT = 1060.0;
            refuseTransfers = true;
            Watching();
            ut = 1061.0;
            watched = "rec-r1";
            Assert.Null(RewatchSession.RequestJump(BoosterRow()));
            Frame();
            RewatchSession.RequestEnd(RewatchLeaveReason.MissionEnded);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.True(Logged("End request reason=MissionEnded held: the jump's follow moves the watch to line=L-B"));
            RewatchSession.RequestCancelJump("profile-stop");
            Frame();
            Assert.True(Logged("End request reason=MissionEnded released"));
            Assert.NotEqual(RewatchState.Watching, RewatchSession.State);
        }

        // catches: V's Steam rewatch 2026-12-15: the watch sat on an ended recording of the row's
        // own line, the follow read it as arrived (or never moved it), and the visit ended mid-jump.
        [Fact]
        public void DecideTick_WatchOnAnEndedPieceOfTheLine_HandsOverAfterOneSecond()
        {
            RewatchFollowPick pick = RewatchJumpFollow.Resolve(lines, "L-R", 1500.0);
            Assert.True(RewatchJumpFollow.WatchedPieceEnded(lines, pick, "rec-r1", "L-R", 1500.0));
            Assert.False(RewatchJumpFollow.WatchedPieceEnded(lines, pick, "rec-r2", "L-R", 1500.0));
            Assert.False(RewatchJumpFollow.WatchedPieceEnded(lines, pick, "rec-b", "L-B", 1500.0));
            Assert.False(RewatchJumpFollow.WatchedPieceEnded(lines, pick, null, "L-R", 1500.0));
            Assert.False(RewatchJumpFollow.WatchedPieceEnded(lines,
                RewatchJumpFollow.Resolve(lines, "L-R", 1060.0), "rec-r1", "L-R", 1060.0));

            Assert.Equal(RewatchFollowStep.Keep,
                RewatchJumpFollow.DecideTick(pick, "L-R", true, 1500.0, double.NaN, false, double.NaN, 0, 0.5));
            Assert.Equal(RewatchFollowStep.Transfer,
                RewatchJumpFollow.DecideTick(pick, "L-R", true, 1500.0, double.NaN, false, double.NaN, 0, 1.0));
            Assert.Equal(RewatchFollowStep.Wait,
                RewatchJumpFollow.DecideTick(pick, "L-R", true, 1500.0, double.NaN, true, double.NaN, 0, 1.0));
            // After the arrival: not done while ended, then handed over, then given up.
            Assert.Equal(RewatchFollowStep.Keep,
                RewatchJumpFollow.DecideTick(pick, "L-R", false, 1500.0, 1500.0, false, double.NaN, 0, 0.5));
            Assert.Equal(RewatchFollowStep.Transfer,
                RewatchJumpFollow.DecideTick(pick, "L-R", false, 1501.0, 1500.0, false, double.NaN, 0, 1.5));
            Assert.Equal(RewatchFollowStep.GiveUp,
                RewatchJumpFollow.DecideTick(pick, "L-R", false, 1511.0, 1500.0, false, double.NaN, 0, 11.0));
        }

        [Fact]
        public void Jump_WatchStuckOnAnEndedPieceOfTheRowLine_MovesOn_AndHoldsTheMissionEnd()
        {
            Watching();
            ut = 1200.0;
            watched = "rec-r1";
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest
            {
                RowKey = "late-r", Label = "Late", RowUT = 1990.0, TargetUT = 1980.0, LeadSeconds = 10.0,
                Source = "profile", LineId = "L-R",
            }));
            Frame();
            RewatchSession.RequestEnd(RewatchLeaveReason.MissionEnded);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.True(Logged("End request reason=MissionEnded held"));
            for (int f = 0; f < 200000 && RewatchSession.LastJumpOutcome != RewatchJumpOutcome.Arrived; f++)
                Frame();
            for (int f = 0; f < 100; f++)
                Frame();
            Assert.Equal("rec-r2", transfers.Single().Item1);
            Assert.Equal("rec-r2", watched);
            Assert.True(Logged("the watch is on an ended recording of its line watched=rec-r1 pick=rec-r2"));
            Assert.True(Logged("Jump follow done row=late-r line=L-R watched=rec-r2"));
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.False(Logged("End request reason=MissionEnded released"));
        }

        // catches: a held end dropped with the follow while the watched recording itself still flies.
        [Fact]
        public void MissionEnd_WatchedRecordingStillFlies_TheStoppedFollowLeavesItToTheLostWatch()
        {
            Watching();
            ut = 1000.0;
            watched = "rec-r1";
            Assert.Null(RewatchSession.RequestJump(BoosterRow()));
            Frame();
            RewatchSession.RequestEnd(RewatchLeaveReason.MissionEnded);
            RewatchSession.RequestCancelJump("profile-stop");
            Frame();
            Assert.True(Logged("End request reason=MissionEnded released"));
            Assert.True(RewatchSession.LostWatchActive);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
        }

        // catches: a watch lost during a jump on its own line, whose recording still flies, ending
        // the visit, or being held anew (one log line) in every frame: the far watch asks each frame.
        [Fact]
        public void MissionEnd_OnTheRowLineWhileItsRecordingFlies_HeldOnce_TriedAfterTheJump()
        {
            Watching();
            ut = 1500.0;
            watched = "rec-r2";
            var tried = new List<string>();
            RewatchSession.NextShipTransferForTesting = id =>
            {
                tried.Add(id);
                return true;
            };
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest
            {
                RowKey = "late-r", Label = "Late", RowUT = 1990.0, TargetUT = 1980.0, LeadSeconds = 10.0,
                Source = "profile", LineId = "L-R",
            }));
            Frame();
            for (int f = 0; f < 200000 && RewatchSession.LastJumpOutcome != RewatchJumpOutcome.Arrived; f++)
            {
                RewatchSession.RequestEnd(RewatchLeaveReason.MissionEnded);
                Assert.Empty(tried);
                Frame();
            }
            Assert.Equal(RewatchJumpOutcome.Arrived, RewatchSession.LastJumpOutcome);
            for (int f = 0; f < 200 && RewatchSession.LostWatchActive; f++)
                Frame();
            Assert.Equal(new[] { "rec-r2" }, tried.ToArray());
            Assert.Equal(1, logLines.Count(l => l.Contains("End request reason=MissionEnded held")));
            Assert.True(Logged("Lost watch found again from=rec-r2 to=rec-r2 "));
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
        }

        // catches: an end on the row's line with nothing further flying held for good.
        [Fact]
        public void MissionEnd_OnTheRowLineWithNoOtherPieceFlying_IsNotHeld()
        {
            lines[0].Pieces[1] = Piece("rec-r2", 1060.0, 1490.0);
            Watching();
            ut = 1500.0;
            watched = "rec-r2";
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest
            {
                RowKey = "late-r", Label = "Late", RowUT = 1990.0, TargetUT = 1980.0, LeadSeconds = 10.0,
                Source = "profile", LineId = "L-R",
            }));
            Frame();
            RewatchSession.RequestEnd(RewatchLeaveReason.MissionEnded);
            Assert.False(Logged("End request reason=MissionEnded held"));
        }

        // ------------------------------------------------------------------ the seam's vessel=

        // catches: vessel= read without to=, or a missing / doubled name picked silently.
        [Fact]
        public void Seam_VesselKey_ParseAndResolve()
        {
            TestCommandRewatch.Args args;
            Assert.Null(TestCommandRewatch.TryParseArgs("jump", null, null, null, "last", null, null, null, null,
                "GS1 Probe", out args));
            Assert.Equal("GS1 Probe", args.Vessel);
            Assert.Equal("last", args.To);
            Assert.Equal(TestCommandRewatch.ArgUnreadReason, TestCommandRewatch.TryParseArgs("jump", null, null, null,
                null, "k", null, null, null, "GS1 Probe", out args));
            Assert.Equal(TestCommandRewatch.VesselNotFoundReason, TestCommandRewatch.TryParseArgs("jump", null, null,
                null, "next", null, null, null, null, " ", out args));
            Assert.Equal(TestCommandRewatch.ArgUnreadReason, TestCommandRewatch.TryParseArgs("status", null, null,
                null, null, null, null, null, null, "GS1 Probe", out args));

            var profile = new MissionProfile();
            var root = new MissionProfileLine { LineId = "L1", Name = "GS1" };
            var probe = new MissionProfileLine { LineId = "L2", Name = "GS1 Probe" };
            var twinA = new MissionProfileLine { LineId = "L3", Name = "Twin" };
            var twinB = new MissionProfileLine { LineId = "L4", Name = "Twin" };
            var partner = new MissionProfileLine { LineId = "L5", Name = "Partner", IsPartner = true };
            root.Children.Add(probe);
            root.Children.Add(twinA);
            root.Children.Add(twinB);
            root.Children.Add(partner);
            profile.Lines.Add(root);
            string reason;
            Assert.Equal("L2", TestCommandRewatch.ResolveVesselLineId(profile, "GS1 Probe", out reason));
            Assert.Null(reason);
            Assert.Null(TestCommandRewatch.ResolveVesselLineId(profile, "Twin", out reason));
            Assert.Equal(TestCommandRewatch.VesselAmbiguousReason, reason);
            Assert.Null(TestCommandRewatch.ResolveVesselLineId(profile, "Partner", out reason));
            Assert.Equal(TestCommandRewatch.VesselNotFoundReason, reason);
            Assert.Null(TestCommandRewatch.ResolveVesselLineId(profile, "gs1 probe", out reason));
        }
    }
}
