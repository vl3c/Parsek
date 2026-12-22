using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Mission Rewatch's jump to a mission moment (docs/dev/design-mission-rewatch.md 13; owner
    /// rulings 2026-12-01 18:44Z to 19:57Z): F toggles the rewatched mission's Profile only in a
    /// rewatch, the Profile rows' jump cells, the target UT with the 10 s / 30 s leads, the shared
    /// stepped slowdown (owner 2026-12-03: one rung at a time, each eased like stock's over 1 s and
    /// held 1 s) with the seam cap, arrival at 1x, cancel by a warp key or a rate the jump did not
    /// set, retarget by another row, and the seam's op=jump. The session simulation models stock's
    /// eased change: the rate lerps from the live rate to the new rung over 1 real second.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchJumpTests : IDisposable
    {
        private static readonly float[] Rails = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();
        private int warpIndex;
        private double ut;
        private bool paused;
        private bool warpKey;
        private float realNow;
        private readonly List<int> requests = new List<int>();
        private readonly List<bool> instants = new List<bool>();
        private readonly List<float> requestReals = new List<float>();
        // Stock's eased change, simulated: the rate lerps from easeFrom to the rung over the ease.
        private int easeTo = -1;
        private double easeFrom;
        private float easeStart;

        public MissionRewatchJumpTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => screenMessages.Add(m);
            RewatchSession.ResetForTesting();
            RewatchSession.InstallHooks();
            RewatchSession.RealtimeForTesting = () => realNow;
            RewatchSession.UniversalTimeForTesting = () => ut;
            RewatchSession.WarpRateIndexForTesting = () => warpIndex;
            RewatchSession.WarpRateForTesting = () => (float)LiveRate();
            RewatchSession.PausedForTesting = () => paused;
            RewatchSession.WarpTo1xForTesting = () => warpIndex = 0;
            RewatchSession.WarpKeyPressedForTesting = () => warpKey;
            RewatchSession.WarpRatesForTesting = () => Rails;
            RewatchSession.FrameBoundRealSForTesting = () => 0.02;
            RewatchSession.SetWarpRateForTesting = (i, instant) =>
            {
                // Stock's eased change starts from its previous TARGET rate (decompiled
                // assumeWarpRate: last_rate = tgt_rate), not the live one.
                double from = Rails[warpIndex];
                requests.Add(i);
                instants.Add(instant);
                requestReals.Add(realNow);
                if (instant)
                {
                    easeTo = -1;
                }
                else
                {
                    easeTo = i;
                    easeFrom = from;
                    easeStart = realNow;
                }
                warpIndex = i;
            };
            RewatchSession.WatchedRecordingIdForTesting = () => "rec-b";
            RewatchSession.JumpSeamsForTesting = () => new List<double>();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RewatchSession.ResetForTesting();
        }

        private void Watching(string tree = "tree-1")
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, tree, "rec-a");
            RewatchSession.SetOverlayFactsForTesting("Mun Express", 1000.0);
        }

        /// <summary>
        /// The live rate: the rung's, or inside an eased change (instant=false) stock's linear lerp
        /// from the rate at the request to the rung over <see cref="RewatchDecisions.WarpStepEaseRealSeconds"/>.
        /// A rate index set directly by a test is its rung's rate.
        /// </summary>
        private double LiveRate()
        {
            if (easeTo >= 0 && easeTo == warpIndex)
            {
                double t = (realNow - easeStart) / RewatchDecisions.WarpStepEaseRealSeconds;
                if (t >= 0.0 && t < 1.0)
                    return easeFrom + (Rails[warpIndex] - easeFrom) * t;
            }
            return Rails[warpIndex];
        }

        /// <summary>One frame: the session's tick, then the clock advances at the live rate for a 0.02 s frame.</summary>
        private void Frame(double frameSeconds = 0.02)
        {
            RewatchSession.Tick();
            ut += LiveRate() * frameSeconds;
            realNow += (float)frameSeconds;
        }

        private static MissionProfileRow Row(string key, MissionProfileRowKind kind, double rowUT,
            ProfilePhaseKind? phase = null, ProfileEventKind? ev = null, string line = "L1", string element = null,
            string location = "")
        {
            return new MissionProfileRow
            {
                Key = key, Kind = kind, UT = rowUT, PhaseKind = phase, EventKind = ev, LineId = line,
                Element = element ?? key, Location = location,
            };
        }

        private static List<MissionProfileRow> Rows()
        {
            return new List<MissionProfileRow>
            {
                Row("sum", MissionProfileRowKind.Summary, double.NaN),
                Row("line", MissionProfileRowKind.Line, 1000.0, element: "Mun Express", location: "Kerbin, Launch Pad"),
                Row("ascent", MissionProfileRowKind.Phase, 1000.0, ProfilePhaseKind.Ascent, location: "Kerbin"),
                Row("stage", MissionProfileRowKind.Event, 1060.0, ev: ProfileEventKind.StageSeparation),
                Row("orbit", MissionProfileRowKind.Phase, 1300.0, ProfilePhaseKind.Orbit, location: "Kerbin"),
                Row("descent", MissionProfileRowKind.Phase, 5000.0, ProfilePhaseKind.Descent, location: "Mun"),
                Row("touch", MissionProfileRowKind.Event, 5200.0, ev: ProfileEventKind.Touchdown),
                Row("surface", MissionProfileRowKind.Phase, 5200.0, ProfilePhaseKind.SurfaceStay, location: "Mun, Midlands"),
                Row("end", MissionProfileRowKind.Event, 5300.0, ev: ProfileEventKind.End),
            };
        }

        // ------------------------------------------------------------------ the rows

        // catches: the Summary row, the End row (the rewatch ends there), a clipped span, an
        // instant after its line's end or another mission's dock getting a jump button.
        [Fact]
        public void Moments_AreLinesPhasesAndEvents_WithAFiniteUT_NotTheEnd()
        {
            List<MissionProfileRow> rows = Rows();
            Assert.False(RewatchJumpRows.IsMoment(rows[0]));
            Assert.True(RewatchJumpRows.IsMoment(rows[1]));
            Assert.True(RewatchJumpRows.IsMoment(rows[2]));
            Assert.True(RewatchJumpRows.IsMoment(rows[3]));
            Assert.False(RewatchJumpRows.IsMoment(rows[8]));
            Assert.False(RewatchJumpRows.IsMoment(new MissionProfileRow { Kind = MissionProfileRowKind.Phase, UT = 5, IsClipped = true }));
            Assert.False(RewatchJumpRows.IsMoment(new MissionProfileRow { Kind = MissionProfileRowKind.Event, UT = 5, IsAfterLineEnd = true }));
            Assert.False(RewatchJumpRows.IsMoment(new MissionProfileRow { Kind = MissionProfileRowKind.Event, UT = 5, IsOtherMission = true }));
            Assert.False(RewatchJumpRows.IsMoment(new MissionProfileRow { Kind = MissionProfileRowKind.SummaryFact, UT = 5 }));
            Assert.False(RewatchJumpRows.IsMoment(null));
        }

        // catches: the lead read wrong: 5 s before an ordinary moment, 30 s before a touchdown,
        // splashdown, dock or the surface-stay / docked phase they open (owner ruling).
        [Fact]
        public void JumpColumn_IsHeadedWarpTo_WithTripleChevronButtons()
        {
            // Owner 2026-12-02: the column reads "Warp to..." (the Missions window's own warp
            // wording) and its buttons read ">>>"; the running jump's stop reads "1x" (owner
            // 2026-12-10: it says the press drops the warp to 1x).
            Assert.Equal("Warp to...", MissionProfileWindowUI.JumpColumnHeader);
            Assert.Equal(">>>", RewatchJumpRows.CellAheadLabel);
            Assert.Equal("1x", RewatchJumpRows.CellTargetLabel);
        }

        [Theory]
        [InlineData(0f, 64f)]
        [InlineData(-5f, 64f)]
        [InlineData(float.NaN, 64f)]
        [InlineData(40f, 64f)]
        [InlineData(58f, 64f)]
        [InlineData(61.2f, 68f)]
        [InlineData(80f, 86f)]
        public void JumpColumnWidth_FitsTheWidestMeasuredContent_NeverBelowTheFloor(float measured, float expected)
        {
            // The width is the widest measured content (header or button) plus the slack,
            // rounded up, and never narrower than the floor: the header and the >>> button
            // always fit, whatever font size the skin carries.
            Assert.Equal(expected, MissionProfileWindowUI.ResolveJumpColumnWidth(measured));
            if (!float.IsNaN(measured) && measured > 0f)
                Assert.True(MissionProfileWindowUI.ResolveJumpColumnWidth(measured) >= measured);
        }

        // catches: the jump button's label drawn off centre when the skin pads one side more
        // than the other (owner 2026-12-10: the label sits in the middle of the button).
        [Theory]
        [InlineData(6, 6, 6)]
        [InlineData(4, 10, 10)]
        [InlineData(10, 4, 10)]
        [InlineData(0, 0, 0)]
        [InlineData(-3, -1, 0)]
        public void JumpButtonSidePadding_IsEvenOnBothSides(int left, int right, int expected)
        {
            Assert.Equal(expected, MissionProfileWindowUI.CenteredSidePadding(left, right));
        }

        [Fact]
        public void TargetUT_LeadsFiveSeconds_ThirtyForAnArrival()
        {
            List<MissionProfileRow> rows = Rows();
            Assert.Equal(995.0, RewatchJumpRows.TargetUTFor(rows[2]));
            Assert.Equal(4995.0, RewatchJumpRows.TargetUTFor(rows[5]));
            Assert.Equal(5170.0, RewatchJumpRows.TargetUTFor(rows[6]));
            Assert.Equal(5170.0, RewatchJumpRows.TargetUTFor(rows[7]));
            Assert.True(RewatchJumpRows.IsArrival(Row("dock", MissionProfileRowKind.Event, 1, ev: ProfileEventKind.Docking)));
            Assert.True(RewatchJumpRows.IsArrival(Row("sp", MissionProfileRowKind.Event, 1, ev: ProfileEventKind.Splashdown)));
            Assert.True(RewatchJumpRows.IsArrival(Row("dk", MissionProfileRowKind.Phase, 1, ProfilePhaseKind.Docked)));
            Assert.False(RewatchJumpRows.IsArrival(rows[5]));
        }

        // catches: a row behind the clock offered as a jump (time only moves forward), a target
        // within 2 s of the clock counted as ahead, the running jump's row not offering the stop,
        // the current phase not marked, and cells live while the rewatch enters or ends.
        [Fact]
        public void RowState_AheadPassedCurrentTargetNotNow()
        {
            List<MissionProfileRow> rows = Rows();
            var facts = new RewatchJumpFacts { InVisit = true, Watching = true, NowUT = 1100.0 };
            string current = RewatchJumpRows.FindCurrentRowKey(rows, "L1", facts.NowUT);
            Assert.Equal("stage", current);
            Assert.Equal(RewatchJumpRowState.None, RewatchJumpRows.DecideRowState(rows[0], facts, current));
            Assert.Equal(RewatchJumpRowState.Passed, RewatchJumpRows.DecideRowState(rows[2], facts, current));
            Assert.Equal(RewatchJumpRowState.Current, RewatchJumpRows.DecideRowState(rows[3], facts, current));
            Assert.Equal(RewatchJumpRowState.Ahead, RewatchJumpRows.DecideRowState(rows[4], facts, current));
            Assert.Equal(RewatchJumpRowState.None, RewatchJumpRows.DecideRowState(rows[8], facts, current));
            // 2 s rule: target 1295 is ahead of 1292.9, not of 1293.
            facts.NowUT = 1292.9;
            Assert.Equal(RewatchJumpRowState.Ahead, RewatchJumpRows.DecideRowState(rows[4], facts, null));
            facts.NowUT = 1293.0;
            Assert.Equal(RewatchJumpRowState.Passed, RewatchJumpRows.DecideRowState(rows[4], facts, null));
            facts.NowUT = 1100.0;
            facts.Running = true;
            facts.TargetRowKey = "descent";
            Assert.Equal(RewatchJumpRowState.Target, RewatchJumpRows.DecideRowState(rows[5], facts, current));
            Assert.Equal(RewatchJumpRowState.Ahead, RewatchJumpRows.DecideRowState(rows[6], facts, current));
            facts.Watching = false;
            Assert.Equal(RewatchJumpRowState.NotNow, RewatchJumpRows.DecideRowState(rows[6], facts, current));
            Assert.Equal(RewatchJumpRowState.None, RewatchJumpRows.DecideRowState(rows[0], facts, current));
        }

        // catches: the green mark stuck on a top-level phase while the mission is at an event
        // or a sub-entry under it (owner 2026-12-13: "down to the current subentry ... just
        // like the warp buttons"), the mark lagging the greyed cells, and a tie at one UT
        // picking the shallower row.
        [Fact]
        public void CurrentRow_IsTheDeepestGreyedMomentOfTheWatchedLine()
        {
            List<MissionProfileRow> rows = Rows();
            rows.Add(Row("lander-orbit", MissionProfileRowKind.Phase, 1200.0, ProfilePhaseKind.Orbit, line: "L2"));
            // Every moment still ahead: no mark.
            Assert.Null(RewatchJumpRows.FindCurrentRowKey(rows, "L1", 980.0));
            // The pad countdown 7 s before launch: the launch cells are grey, the mark is on the
            // ascent (the header and the phase share the UT; the phase is the deeper row).
            Assert.Equal("ascent", RewatchJumpRows.FindCurrentRowKey(rows, "L1", 993.0));
            // An event under the phase: the mark moves down to it.
            Assert.Equal("stage", RewatchJumpRows.FindCurrentRowKey(rows, "L1", 1250.0));
            Assert.Equal("lander-orbit", RewatchJumpRows.FindCurrentRowKey(rows, "L2", 1250.0));
            // In sync with the cells: the orbit cell greys 7 s before its UT, and so the mark moves.
            Assert.Equal("stage", RewatchJumpRows.FindCurrentRowKey(rows, "L1", 1292.9));
            Assert.Equal(RewatchJumpRowState.Ahead, RewatchJumpRows.DecideRowState(rows[4],
                new RewatchJumpFacts { InVisit = true, Watching = true, NowUT = 1292.9 }, null));
            Assert.Equal("orbit", RewatchJumpRows.FindCurrentRowKey(rows, "L1", 1293.0));
            // The touchdown and the surface stay share a UT: the surface stay (later in the table).
            Assert.Equal("surface", RewatchJumpRows.FindCurrentRowKey(rows, "L1", 5250.0));
            // The End row is no moment, so the mark stays on the last moment past it.
            Assert.Equal("surface", RewatchJumpRows.FindCurrentRowKey(rows, "L1", 6000.0));
        }

        // catches: a sub-phase or a burn inside a group missed because only top-level phases
        // counted, and a moment another mission recorded (or one past the line's end) marked.
        [Fact]
        public void CurrentRow_ReachesSubPhasesAndSingleBurns_NotForeignRows()
        {
            var rows = new List<MissionProfileRow>
            {
                Row("line", MissionProfileRowKind.Line, 1000.0),
                Row("orbit", MissionProfileRowKind.Phase, 1000.0, ProfilePhaseKind.Orbit),
                Row("sub", MissionProfileRowKind.Phase, 1500.0, ProfilePhaseKind.Orbit),
                Row("burns", MissionProfileRowKind.Event, 2000.0, ev: ProfileEventKind.Burn),
                Row("burn1", MissionProfileRowKind.Event, 2000.0, ev: ProfileEventKind.Burn),
                Row("burn2", MissionProfileRowKind.Event, 2100.0, ev: ProfileEventKind.Burn),
            };
            rows[2].ParentKey = "orbit";
            rows[3].ParentKey = "sub";
            rows[4].ParentKey = "burns";
            rows[5].ParentKey = "burns";
            Assert.Equal("sub", RewatchJumpRows.FindCurrentRowKey(rows, "L1", 1600.0));
            Assert.Equal("burn1", RewatchJumpRows.FindCurrentRowKey(rows, "L1", 2050.0));
            Assert.Equal("burn2", RewatchJumpRows.FindCurrentRowKey(rows, "L1", 2200.0));
            var other = Row("other-dock", MissionProfileRowKind.Event, 2300.0, ev: ProfileEventKind.Docking);
            other.IsOtherMission = true;
            var late = Row("late", MissionProfileRowKind.Event, 2300.0, ev: ProfileEventKind.Undocking);
            late.IsAfterLineEnd = true;
            rows.Add(other);
            rows.Add(late);
            Assert.Equal("burn2", RewatchJumpRows.FindCurrentRowKey(rows, "L1", 2400.0));
            Assert.Null(RewatchJumpRows.FindCurrentRowKey(null, "L1", 2400.0));
            Assert.Null(RewatchJumpRows.FindCurrentRowKey(rows, "L1", double.NaN));
        }

        // catches: the mark on another vessel's simultaneous row (owner 2026-12-13: "the
        // on-screen watched entry, not some other simultaneous entry which does not have the
        // camera"): the lander's EVA row and the kerbal's own rows overlap in time.
        [Fact]
        public void CurrentRow_StaysOnTheCameraVesselsLine_WhenLinesOverlap()
        {
            var rows = new List<MissionProfileRow>
            {
                Row("lander", MissionProfileRowKind.Line, 1000.0, line: "LANDER"),
                Row("surface", MissionProfileRowKind.Phase, 1000.0, ProfilePhaseKind.SurfaceStay, line: "LANDER"),
                Row("eva", MissionProfileRowKind.Event, 1100.0, ev: ProfileEventKind.Eva, line: "LANDER"),
                Row("kerbal", MissionProfileRowKind.Line, 1100.0, line: "KERBAL"),
                Row("walk", MissionProfileRowKind.Phase, 1100.0, ProfilePhaseKind.SurfaceStay, line: "KERBAL"),
                Row("placed", MissionProfileRowKind.Event, 1200.0, ev: ProfileEventKind.PartPlaced, line: "KERBAL"),
            };
            // The kerbal's later Part placed row is the latest greyed row overall; the lander's
            // camera still marks the lander's own EVA row.
            Assert.Equal("eva", RewatchJumpRows.FindCurrentRowKey(rows, "LANDER", 1300.0));
            Assert.Equal("placed", RewatchJumpRows.FindCurrentRowKey(rows, "KERBAL", 1300.0));
        }

        // catches: the mark falling back to the first line (another vessel) when the watched
        // recording is unknown or its line is not drawn, and a Re-Fly bridge's line marking
        // nothing although its pieces are drawn on the line it was carried into.
        [Fact]
        public void MarkedLine_IsTheCameraVesselsDrawnLine_NeverAFallback()
        {
            var profile = new MissionProfile();
            var lander = new MissionProfileLine { LineId = "LANDER" };
            lander.Pieces.Add(new Recording { RecordingId = "rec-lander" });
            var kerbal = new MissionProfileLine { LineId = "KERBAL" };
            kerbal.Pieces.Add(new Recording { RecordingId = "rec-kerbal" });
            var hop = new MissionProfileLine { LineId = "HOP", CollapsedToEvent = true };
            hop.Pieces.Add(new Recording { RecordingId = "rec-hop" });
            var fork = new MissionProfileLine { LineId = "FORK", MergedIntoLineId = "LANDER" };
            fork.Pieces.Add(new Recording { RecordingId = "rec-fork" });
            lander.Children.Add(kerbal);
            lander.Children.Add(hop);
            lander.Children.Add(fork);
            profile.Lines.Add(lander);
            Assert.Equal("LANDER", RewatchJumpRows.ResolveMarkedLineId(profile, "rec-lander"));
            Assert.Equal("KERBAL", RewatchJumpRows.ResolveMarkedLineId(profile, "rec-kerbal"));
            Assert.Equal("LANDER", RewatchJumpRows.ResolveMarkedLineId(profile, "rec-fork"));
            Assert.Null(RewatchJumpRows.ResolveMarkedLineId(profile, "rec-hop"));
            Assert.Null(RewatchJumpRows.ResolveMarkedLineId(profile, "nope"));
            Assert.Null(RewatchJumpRows.ResolveMarkedLineId(profile, null));
            Assert.Null(RewatchJumpRows.ResolveMarkedLineId(null, "rec-lander"));
            // A bridge cycle ends instead of spinning.
            var a = new MissionProfileLine { LineId = "A", MergedIntoLineId = "B" };
            a.Pieces.Add(new Recording { RecordingId = "rec-a" });
            var b = new MissionProfileLine { LineId = "B", MergedIntoLineId = "A" };
            var cyc = new MissionProfile();
            cyc.Lines.Add(a);
            cyc.Lines.Add(b);
            Assert.Null(RewatchJumpRows.ResolveMarkedLineId(cyc, "rec-a"));
        }

        // catches: the mark vanishing when the current row sits inside a closed caret (a burn
        // group starts closed): the nearest drawn row up its parent chain carries it instead.
        [Fact]
        public void ShownRow_IsTheRowOrItsNearestDrawnAncestor()
        {
            var rows = new List<MissionProfileRow>
            {
                Row("orbit", MissionProfileRowKind.Phase, 1000.0, ProfilePhaseKind.Orbit),
                Row("burns", MissionProfileRowKind.Event, 2000.0, ev: ProfileEventKind.Burn),
                Row("burn1", MissionProfileRowKind.Event, 2000.0, ev: ProfileEventKind.Burn),
            };
            rows[1].ParentKey = "orbit";
            rows[2].ParentKey = "burns";
            var shown = new HashSet<string>(StringComparer.Ordinal) { "orbit", "burns", "burn1" };
            Assert.Equal("burn1", RewatchJumpRows.ShownRowKey(rows, "burn1", shown.Contains));
            shown.Remove("burn1");
            Assert.Equal("burns", RewatchJumpRows.ShownRowKey(rows, "burn1", shown.Contains));
            shown.Remove("burns");
            Assert.Equal("orbit", RewatchJumpRows.ShownRowKey(rows, "burn1", shown.Contains));
            shown.Clear();
            Assert.Null(RewatchJumpRows.ShownRowKey(rows, "burn1", shown.Contains));
            Assert.Null(RewatchJumpRows.ShownRowKey(rows, null, shown.Contains));
            // A parent cycle ends instead of spinning.
            rows[0].ParentKey = "burn1";
            Assert.Null(RewatchJumpRows.ShownRowKey(rows, "burn1", shown.Contains));
        }

        [Fact]
        public void WatchedLine_IsTheLineHoldingTheRecording_ElseTheFirstDrawn()
        {
            var profile = new MissionProfile();
            var l1 = new MissionProfileLine { LineId = "L1" };
            l1.Pieces.Add(new Recording { RecordingId = "rec-a" });
            var l2 = new MissionProfileLine { LineId = "L2" };
            l2.Pieces.Add(new Recording { RecordingId = "rec-b" });
            l1.Children.Add(l2);
            profile.Lines.Add(l1);
            Assert.Equal("L2", RewatchJumpRows.ResolveWatchedLineId(profile, "rec-b"));
            Assert.Equal("L1", RewatchJumpRows.ResolveWatchedLineId(profile, "rec-a"));
            Assert.Equal("L1", RewatchJumpRows.ResolveWatchedLineId(profile, "nope"));
            Assert.Null(RewatchJumpRows.ResolveWatchedLineId(null, "rec-a"));
        }

        [Fact]
        public void NextAndLast_PickTheEarliestAndLatestMomentAhead()
        {
            List<MissionProfileRow> rows = Rows();
            Assert.Equal("stage", RewatchJumpRows.FindNextMoment(rows, 1000.0).Key);
            Assert.Equal("orbit", RewatchJumpRows.FindNextMoment(rows, 1053.5).Key);
            // The last moment ahead: the touchdown and the surface stay share 5170; table order wins.
            Assert.Equal("touch", RewatchJumpRows.FindLastMoment(rows, 1000.0).Key);
            Assert.Null(RewatchJumpRows.FindNextMoment(rows, 5169.0));
            // A debris line's later moment is no moment of the watched line.
            rows.Add(Row("debris-end", MissionProfileRowKind.Event, 9000.0, ev: ProfileEventKind.Splashdown, line: "L9"));
            Assert.Equal("debris-end", RewatchJumpRows.FindLastMoment(rows, 1000.0).Key);
            Assert.Equal("touch", RewatchJumpRows.FindLastMoment(rows, 1000.0, "L1").Key);
            Assert.Equal("stage", RewatchJumpRows.FindNextMoment(rows, 1000.0, "L1").Key);
        }

        // catches: the screen message naming no body for an event (its phase's body is the one).
        [Fact]
        public void Request_TakesTheBodyFromTheRowOrTheRowAbove()
        {
            List<MissionProfileRow> rows = Rows();
            RewatchJumpRequest r = RewatchJumpRows.BuildRequest(rows, rows[6], "profile");
            Assert.Equal("touch", r.RowKey);
            Assert.Equal("Mun", r.Body);
            Assert.Equal(5170.0, r.TargetUT);
            Assert.Equal(30.0, r.LeadSeconds);
            Assert.Equal("Mun", RewatchJumpRows.BuildRequest(rows, rows[7], "profile").Body);
            Assert.Equal("Kerbin", RewatchJumpRows.BuildRequest(rows, rows[1], "profile").Body);
        }

        // catches: a jump hover outgrowing the Profile window's one-line strip.
        [Fact]
        public void JumpHovers_FitTheProfileStrip()
        {
            int budget = TooltipEchoBox.BudgetChars(MissionProfileWindowUI.DefaultWindowWidth, TooltipEchoBox.SingleLine);
            foreach (string tip in new[] { RewatchJumpRows.AheadTooltip, RewatchJumpRows.AheadArrivalTooltip,
                RewatchJumpRows.TargetTooltip, RewatchJumpRows.PassedTooltip, RewatchJumpRows.CurrentTooltip,
                RewatchJumpRows.NotNowTooltip })
            {
                Assert.DoesNotContain("\n", tip);
                Assert.True(tip.Length <= budget, tip);
            }
        }

        // ------------------------------------------------------------------ the ladder

        // catches: the shared ladder losing the harness verb's answers (2.5 s to enter a rung, 0.5 s at 5x).
        [Theory]
        [InlineData(0.0, 0)]
        [InlineData(2.0, 0)]
        [InlineData(2.5, 1)]
        [InlineData(24.9, 1)]
        [InlineData(25.0, 2)]
        [InlineData(250.0, 4)]
        [InlineData(1e7, 7)]
        public void SharedLadder_KeepsTheHarnessVerbsMargins(double remaining, int expected)
        {
            Assert.Equal(expected, TestCommandWarpToUT.SelectRateIndex(remaining, Rails, 7, 0.0));
            Assert.Equal(expected, WarpLadder.SelectRateIndex(remaining, Rails, 7, 0.0, 0,
                TestCommandWarpToUT.MinRealSecondsAtRate, TestCommandWarpToUT.HoldMinRealSeconds,
                TestCommandWarpToUT.BottomRungMinRealSeconds));
        }

        // catches: the jump stepping down as slowly as the lane verb (22 s a tenfold step), or not
        // through the shared stepped slowdown (each lower rung's 1 s ease plus, at 1000x and below,
        // its 1 s hold, then one Update): 5x needs 3.1 s, 10x 15.7, 50x 56.5, 100x 182.5, 1000x
        // 850.5, 10000x 7620.5, 100000x 65320.5 game seconds to the target (74330.5 with a hold at
        // 10000x, the rule before 2026-12-19). A rung above 1000x also budgets its ease's per-tick
        // overshoot, half a physics tick of the rate drop: 90 s from 10000x, 900 s from 100000x.
        [Theory]
        [InlineData(3.09, 0)]
        [InlineData(3.11, 1)]
        [InlineData(15.71, 2)]
        [InlineData(56.51, 3)]
        [InlineData(182.49, 3)]
        [InlineData(182.51, 4)]
        [InlineData(850.51, 5)]
        [InlineData(7620.4, 5)]
        [InlineData(7620.6, 6)]
        [InlineData(65320.4, 6)]
        [InlineData(65320.6, 7)]
        [InlineData(1e7, 7)]
        public void JumpLadder_IsTheSteppedSlowdown(double remaining, int expected)
        {
            Assert.Equal(expected, RewatchJumpDrive.SelectRateIndex(0.0, remaining, double.NaN, Rails, 7, 0.02));
            Assert.Equal(WarpLadder.SteppedRateIndex(remaining, Rails, 7, 0, RewatchDecisions.WarpStepSettleRealSeconds,
                RewatchDecisions.WarpStepEaseRealSeconds, 0.02, RewatchJumpDrive.HoldMaxRate),
                RewatchJumpDrive.SelectRateIndex(0.0, remaining, double.NaN, Rails, 7, 0.02));
        }

        // catches: the jump's rungs above 1000x holding again (the owner's 2026-12-19 rule), or the
        // threshold applied to the end approach and the other ladders, which keep every hold.
        [Fact]
        public void HoldMaxRate_DropsTheHoldAbove1000x_OnlyWhereAsked()
        {
            Assert.Equal(1000.0, RewatchJumpDrive.HoldMaxRate);
            // 100000x with every hold needs 74330.5 game s; with no hold above 1000x 65320.5.
            Assert.Equal(6, WarpLadder.SteppedRateIndex(70000.0, Rails, 7, 0, 1.0, 1.0, 0.02));
            Assert.Equal(7, WarpLadder.SteppedRateIndex(70000.0, Rails, 7, 0, 1.0, 1.0, 0.02, 1000.0));
            // An infinite threshold is the old rule exactly.
            for (double rem = 1.0; rem < 2e5; rem *= 1.37)
                Assert.Equal(WarpLadder.SteppedRateIndex(rem, Rails, 7, 0, 1.0, 1.0, 0.02),
                    WarpLadder.SteppedRateIndex(rem, Rails, 7, 0, 1.0, 1.0, 0.02, double.PositiveInfinity));
        }

        // catches: a chain seam crossed above the seam cap (the far watch's hand-over then misses the
        // successor), and the cap held after the seam's pass window.
        [Fact]
        public void JumpLadder_SlowsToTheSeamCap_AcrossASeam()
        {
            // Far from the seam: the top rung.
            Assert.Equal(7, RewatchJumpDrive.SelectRateIndex(0.0, 1e7, 1e6, Rails, 7, 0.02));
            // Above the cap a rung needs its stepped descent to 100x plus one Update, ending
            // SeamLeadSeconds (120) before the seam: 1000x 120 + 550 + 20 s, 10000x 120 + 7140 + 200 s
            // (its ease budgets 90 s of per-tick overshoot).
            Assert.Equal(5, RewatchJumpDrive.SelectRateIndex(1e6 - 691.0, 1e7, 1e6, Rails, 7, 0.02));
            Assert.Equal(4, RewatchJumpDrive.SelectRateIndex(1e6 - 689.0, 1e7, 1e6, Rails, 7, 0.02));
            Assert.Equal(6, RewatchJumpDrive.SelectRateIndex(1e6 - 7461.0, 1e7, 1e6, Rails, 7, 0.02));
            Assert.Equal(5, RewatchJumpDrive.SelectRateIndex(1e6 - 7459.0, 1e7, 1e6, Rails, 7, 0.02));
            // 100000x: 120 + 550 + 1000 (the 1000x hold) + 5590 + 55900 + 2000 s; no hold at 10000x,
            // each ease above 1000x budgets its per-tick overshoot.
            Assert.Equal(7, RewatchJumpDrive.SelectRateIndex(1e6 - 65161.0, 1e7, 1e6, Rails, 7, 0.02));
            Assert.Equal(6, RewatchJumpDrive.SelectRateIndex(1e6 - 65159.0, 1e7, 1e6, Rails, 7, 0.02));
            // Inside the 120 s lead: the cap.
            Assert.Equal(4, RewatchJumpDrive.SelectRateIndex(1e6 - 119.0, 1e7, 1e6, Rails, 7, 0.02));
            // 300 s left: 100x (the cap).
            Assert.Equal(4, RewatchJumpDrive.SelectRateIndex(1e6 - 300.0, 1e7, 1e6, Rails, 7, 0.02));
            // Inside the pass window: still the cap.
            Assert.Equal(4, RewatchJumpDrive.SelectRateIndex(1e6 + 10.0, 1e7, 1e6, Rails, 7, 0.02));
            // A rung under the cap is never lifted: near the target the target's slowdown wins.
            Assert.Equal(1, RewatchJumpDrive.SelectRateIndex(1e6 - 300.0, 1e6 - 290.0, 1e6, Rails, 7, 0.02));
            Assert.Equal(0, RewatchJumpDrive.SelectRateIndex(1e6 - 300.0, 1e6 - 297.0, 1e6, Rails, 7, 0.02));
            // A ladder with no rung at or under the cap but 1x: the seam's descent ends at 1x.
            var steep = new[] { 1f, 1000f, 100000f };
            Assert.Equal(0, RewatchJumpDrive.SelectRateIndex(1e6 - 300.0, 1e7, 1e6, steep, 2, 0.02));
        }

        [Fact]
        public void NextSeam_IsTheFirstNotCleared_BeforeTheTarget()
        {
            var seams = new List<double> { 5000.0, 2000.0, 9000.0 };
            Assert.Equal(2000.0, RewatchJumpDrive.NextSeamUT(seams, 1000.0, 8000.0));
            Assert.Equal(2000.0, RewatchJumpDrive.NextSeamUT(seams, 2000.0 + RewatchJumpDrive.SeamPassSeconds - 1.0, 8000.0));
            Assert.Equal(5000.0, RewatchJumpDrive.NextSeamUT(seams, 2000.0 + RewatchJumpDrive.SeamPassSeconds, 8000.0));
            Assert.True(double.IsNaN(RewatchJumpDrive.NextSeamUT(seams, 6000.0, 8000.0)));
            Assert.True(double.IsNaN(RewatchJumpDrive.NextSeamUT(null, 0.0, 8000.0)));
        }

        // ------------------------------------------------------------------ the tick

        private static RewatchJumpTickInputs Inputs(double now, double target, int current, int lastApplied = -1,
            int lastRequested = -1)
        {
            return new RewatchJumpTickInputs
            {
                Watching = true, StateName = "Watching", NowUT = now, TargetUT = target, SeamUT = double.NaN,
                CurrentRateIndex = current, LastAppliedIndex = lastApplied, LastRequestedIndex = lastRequested,
                Rates = Rails, CeilingIndex = 7, TickRealS = 0.02,
                CurrentRate = current >= 0 && current < Rails.Length ? Rails[current] : 1f,
                LastRateEventReal = double.NaN,
            };
        }

        // catches: a rate stock or an alarm changed ending the jump (owner 2026-12-19: only the
        // player's own warp input ends it), and a stock warp control not ending it.
        [Fact]
        public void Tick_CancelsOnStateKeyOrWarpControl_NotOnAForeignRate()
        {
            RewatchJumpTickInputs i = Inputs(0, 1e6, 3, 3, 3);
            i.Watching = false;
            i.StateName = "Ending";
            RewatchJumpTickResult r = RewatchJumpDrive.DecideTick(i);
            Assert.Equal(RewatchJumpStep.Cancel, r.Step);
            Assert.Equal("state-Ending", r.Reason);
            i = Inputs(0, 1e6, 3, 3, 3);
            i.WarpKeyPressed = true;
            Assert.Equal("warp-key", RewatchJumpDrive.DecideTick(i).Reason);
            i = Inputs(0, 1e6, 3, 3, 3);
            i.PlayerWarpControl = true;
            Assert.Equal("warp-control", RewatchJumpDrive.DecideTick(i).Reason);
            // The rate moved without the player (a stock limit, an alarm): no cancel, the jump
            // notes the move and waits a quiet second before asking its rung again.
            RewatchJumpTickResult moved = RewatchJumpDrive.DecideTick(Inputs(0, 1e6, 2, 3, 3));
            Assert.NotEqual(RewatchJumpStep.Cancel, moved.Step);
            Assert.True(moved.Moved);
            // Moved above the plan: stepped down at once.
            RewatchJumpTickResult above = RewatchJumpDrive.DecideTick(Inputs(0, 300, 7, 4, 4));
            Assert.True(above.Moved);
            Assert.Equal(RewatchJumpStep.SetRate, above.Step);
            Assert.True(above.Instant);
            // Before the first request any rate is the jump's to change.
            Assert.Equal(RewatchJumpStep.SetRate, RewatchJumpDrive.DecideTick(Inputs(0, 1e6, 2)).Step);
        }

        [Fact]
        public void Tick_PausedHolds_ArrivalDropsTo1xThenArrives()
        {
            RewatchJumpTickInputs i = Inputs(0, 1e6, 3, 3, 3);
            i.Paused = true;
            Assert.Equal(RewatchJumpStep.Paused, RewatchJumpDrive.DecideTick(i).Step);
            RewatchJumpTickResult drop = RewatchJumpDrive.DecideTick(Inputs(1e6 - 0.1, 1e6, 1, 1, 1));
            Assert.Equal(RewatchJumpStep.SetRate, drop.Step);
            Assert.Equal(0, drop.RateIndex);
            Assert.True(drop.Instant);
            Assert.Equal(RewatchJumpStep.Arrived, RewatchJumpDrive.DecideTick(Inputs(1e6 - 0.1, 1e6, 0, 0, 0)).Step);
        }

        // catches: a stop Parsek owns leaving the clock at the rate the jump set (up to 100000x).
        [Fact]
        public void CancelKeepsRate_OnlyForThePlayersOwnRate()
        {
            Assert.True(RewatchJumpDrive.CancelKeepsRate("warp-key"));
            Assert.True(RewatchJumpDrive.CancelKeepsRate("warp-control"));
            Assert.False(RewatchJumpDrive.CancelKeepsRate("rate-changed"));
            Assert.False(RewatchJumpDrive.CancelKeepsRate("profile-stop"));
            Assert.False(RewatchJumpDrive.CancelKeepsRate("player"));
            Assert.False(RewatchJumpDrive.CancelKeepsRate("retarget-jump-target-passed"));
            Assert.False(RewatchJumpDrive.CancelKeepsRate("state-Ending"));
            Assert.False(RewatchJumpDrive.CancelKeepsRate(null));
        }

        // catches: rails ladder indices sent to stock's physics (LOW) mode, which clamps them to 4x.
        [Fact]
        public void Tick_PhysicsWarp_DropsTo1xThenAsksForRails()
        {
            RewatchJumpTickInputs i = Inputs(0, 1e6, 2);
            i.LowMode = true;
            RewatchJumpTickResult drop = RewatchJumpDrive.DecideTick(i);
            Assert.Equal(RewatchJumpStep.SetRate, drop.Step);
            Assert.Equal(0, drop.RateIndex);
            Assert.True(drop.Instant);
            i = Inputs(0, 1e6, 0, 0, 0);
            i.LowMode = true;
            Assert.Equal(RewatchJumpStep.RailsMode, RewatchJumpDrive.DecideTick(i).Step);
            // A warp key still cancels first.
            i.WarpKeyPressed = true;
            Assert.Equal("warp-key", RewatchJumpDrive.DecideTick(i).Reason);
        }

        // catches: a rung stock clamped asked again every frame, a planned step down set instantly
        // (the stepped slowdown plans every step down as stock's 1 s ease), and a step up eased
        // (owner 2026-12-19: the jump starts at its top rate at once).
        [Fact]
        public void Tick_DoesNotReaskAClampedRung_AndEasesOnlyAPlannedStep()
        {
            // Asked 7, stock applied 5: hold while the ladder still wants 7.
            RewatchJumpTickResult clamped = RewatchJumpDrive.DecideTick(Inputs(0, 1e7, 5, 5, 7));
            Assert.Equal(RewatchJumpStep.Hold, clamped.Step);
            Assert.Equal("granted-lower", clamped.Reason);
            // Several rungs down at once: instant (stock's ease would start from 100000x).
            RewatchJumpTickResult down = RewatchJumpDrive.DecideTick(Inputs(0, 300, 7, 7, 7));
            Assert.Equal(RewatchJumpStep.SetRate, down.Step);
            Assert.Equal(4, down.RateIndex);
            Assert.True(down.Instant);
            // One rung down from a settled rate: eased.
            RewatchJumpTickResult last = RewatchJumpDrive.DecideTick(Inputs(0, 3.0, 1, 1, 1));
            Assert.Equal(0, last.RateIndex);
            Assert.False(last.Instant);
            // The same step while the climb into the rung still eases: instant, never a jump back up.
            RewatchJumpTickInputs easing = Inputs(0, 3.0, 1, 1, 1);
            easing.CurrentRate = 3f;
            Assert.True(RewatchJumpDrive.DecideTick(easing).Instant);
            // An instant step down while a climb still eases never sets a rung above the live rate.
            RewatchJumpTickInputs climbing = Inputs(0, 300, 7, 7, 7);
            climbing.CurrentRate = 60f;
            RewatchJumpTickResult low = RewatchJumpDrive.DecideTick(climbing);
            Assert.True(low.Instant);
            Assert.Equal(3, low.RateIndex);
            RewatchJumpTickResult up = RewatchJumpDrive.DecideTick(Inputs(0, 1e7, 0));
            Assert.Equal(7, up.RateIndex);
            Assert.True(up.Instant);
        }

        // catches: a stock clamp under the request re-asked every Update (each request fires stock's
        // onTimeWarpRateChanged and Parsek's background checkpoints): stuck one rung below the
        // request for 100 ticks, the jump asks nothing more.
        [Fact]
        public void Tick_ARateGrantedLower_IsASteadyState()
        {
            int requests = 0;
            for (int t = 0; t < 100; t++)
            {
                RewatchJumpTickInputs i = Inputs(t * 100.0, 1e7, 6, 6, 7);
                i.RealNow = t * 0.02;
                i.LastRateEventReal = 0.0;
                if (RewatchJumpDrive.DecideTick(i).Step == RewatchJumpStep.SetRate)
                    requests++;
            }
            Assert.True(requests <= 1, "requests=" + requests);
            Assert.Equal(0, requests);
        }

        // catches: a rate an alarm or a stock limit lowered never regained (the jump stuck at 1x
        // after an alarm), or regained while the move is fresh (a fight with the alarm's steps).
        [Fact]
        public void Tick_AMovedRate_IsAskedAgainOnceAfterAQuietSecond()
        {
            RewatchJumpTickInputs fresh = Inputs(0, 1e7, 0, 0, 7);
            fresh.ReaskPending = true;
            fresh.RealNow = 10.5;
            fresh.LastRateEventReal = 10.0;
            RewatchJumpTickResult wait = RewatchJumpDrive.DecideTick(fresh);
            Assert.Equal(RewatchJumpStep.Hold, wait.Step);
            Assert.Equal("reask-wait", wait.Reason);
            fresh.RealNow = 11.0;
            RewatchJumpTickResult again = RewatchJumpDrive.DecideTick(fresh);
            Assert.Equal(RewatchJumpStep.SetRate, again.Step);
            Assert.Equal(7, again.RateIndex);
            Assert.True(again.Instant);
            // The tick that sees the move waits too, however old the last request is.
            RewatchJumpTickInputs seen = Inputs(0, 1e7, 0, 7, 7);
            seen.RealNow = 100.0;
            seen.LastRateEventReal = 1.0;
            RewatchJumpTickResult first = RewatchJumpDrive.DecideTick(seen);
            Assert.True(first.Moved);
            Assert.Equal(RewatchJumpStep.Hold, first.Step);
            // A plan that changed is asked at once (a seam's cap lifting).
            RewatchJumpTickInputs plan = Inputs(0, 1e7, 4, 4, 4);
            plan.RealNow = 0.0;
            plan.LastRateEventReal = 0.0;
            Assert.Equal(RewatchJumpStep.SetRate, RewatchJumpDrive.DecideTick(plan).Step);
        }

        // catches: the next eased step taken while the previous ease into the rung still runs (with
        // no hold above 1000x the plan wants it about then): stock would set it instantly or start
        // its lerp from the old target.
        [Fact]
        public void Tick_APlannedStep_WaitsForTheEaseIntoTheRung()
        {
            // At 10000x, 6000 s left: the plan wants 1000x. The live rate still eases down from 100000x.
            RewatchJumpTickInputs easing = Inputs(0, 6000.0, 6, 6, 6);
            easing.CurrentRate = 12000f;
            RewatchJumpTickResult r = RewatchJumpDrive.DecideTick(easing);
            Assert.Equal(RewatchJumpStep.Hold, r.Step);
            Assert.Equal("ease-running", r.Reason);
            easing.CurrentRate = 10000f;
            r = RewatchJumpDrive.DecideTick(easing);
            Assert.Equal(RewatchJumpStep.SetRate, r.Step);
            Assert.Equal(5, r.RateIndex);
            Assert.False(r.Instant);
            // Behind by more than a rung: an instant catch-up, no wait.
            easing.CurrentRate = 12000f;
            easing.TargetUT = 300.0;
            r = RewatchJumpDrive.DecideTick(easing);
            Assert.Equal(RewatchJumpStep.SetRate, r.Step);
            Assert.True(r.Instant);
        }

        // catches: the ease wait checking only that the lower rung fits, not the live rate: mid-ease
        // the live rate is still near the rung above, and one tick of it overshoots a near target.
        [Fact]
        public void Tick_TheEaseWait_IsBoundedByOneTickAtTheLiveRate()
        {
            // At 10000x easing down from 100000x (live 91000x): 5000 s left wants 1000x, and one
            // tick at the live rate (1820 s) still leaves it, so the step waits for the ease.
            RewatchJumpTickInputs i = Inputs(0, 5000.0, 6, 6, 6);
            i.CurrentRate = 91000f;
            Assert.Equal(5, RewatchJumpDrive.SelectRateIndex(i.NowUT, i.TargetUT, i.SeamUT, i.Rates, i.CeilingIndex, i.TickRealS));
            Assert.True(RewatchJumpDrive.EaseWaitKeepsTheStep(i, 5));
            RewatchJumpTickResult r = RewatchJumpDrive.DecideTick(i);
            Assert.Equal(RewatchJumpStep.Hold, r.Step);
            Assert.Equal("ease-running", r.Reason);
            // 1000 s left also wants 1000x, but a tick at 91000x would leave too little: the
            // step is the instant one, no wait.
            i.TargetUT = 1000.0;
            Assert.Equal(5, RewatchJumpDrive.SelectRateIndex(i.NowUT, i.TargetUT, i.SeamUT, i.Rates, i.CeilingIndex, i.TickRealS));
            Assert.False(RewatchJumpDrive.EaseWaitKeepsTheStep(i, 5));
            r = RewatchJumpDrive.DecideTick(i);
            Assert.Equal(RewatchJumpStep.SetRate, r.Step);
            Assert.Equal(5, r.RateIndex);
            Assert.True(r.Instant);
        }

        [Fact]
        public void StartMessage_NamesTheRowTheBodyAndTheClock()
        {
            Assert.Equal("Warping to Descent (Minmus), T+30d 0:50:00",
                RewatchJumpDrive.FormatStartMessage("Descent", "Minmus", "T+30d 0:50:00"));
            Assert.Equal("Warping to Descent, T+1:00", RewatchJumpDrive.FormatStartMessage("Descent", null, "T+1:00"));
        }

        // ------------------------------------------------------------------ F and the lock

        // catches: F acting in a normal watch (owner ruling: normal watch stays simple), while the
        // rewatch enters or ends, or while a text field takes typing.
        [Theory]
        [InlineData((int)RewatchState.Idle, false, false)]
        [InlineData((int)RewatchState.Entering, false, false)]
        [InlineData((int)RewatchState.Watching, false, true)]
        [InlineData((int)RewatchState.Watching, true, false)]
        [InlineData((int)RewatchState.Ending, false, false)]
        [InlineData((int)RewatchState.Restoring, false, false)]
        public void FKey_TogglesTheProfile_OnlyWhileWatchingARewatch(int state, bool textFocused, bool expected)
        {
            Assert.Equal(expected, RewatchJumpDrive.FKeyTogglesProfile((RewatchState)state, textFocused));
        }

        // catches: stock's F (SAS hold) left live on the rewatch drone, or locked in a normal far watch.
        [Fact]
        public void InputLock_TakesSasOnlyOnTheRewatchDrone()
        {
            Assert.Equal(ControlTypes.SAS, FarWatchController.InputLockMaskFor(true) & ControlTypes.SAS);
            Assert.Equal(FarWatchController.InputLockMask, FarWatchController.InputLockMaskFor(false));
            Assert.Equal((ControlTypes)0, FarWatchController.InputLockMask & ControlTypes.SAS);
        }

        // catches: F wired outside the rewatch gate, or the main window's closed state hiding the
        // Profile window F opened.
        [Fact]
        public void Wiring_FIsPolledBesideWAndTheProfileDrawsAlone()
        {
            string src = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadAll(SourceRoot()));
            Assert.Contains("bool fKey = Input.GetKeyDown(KeyCode.F);", src);
            Assert.Contains("RewatchJumpDrive.FKeyTogglesProfile(RewatchSession.State, InputFocusGuard.IsTextFieldFocused())", src);
            Assert.Contains("ui.DrawMissionProfileWindowIfOpen(windowRect);", src);
            string far = SourceScanText.StripCSharpComments(File.ReadAllText(Path.Combine(SourceRoot(), "Controllers", "FarWatchController.cs")));
            Assert.Contains("ControlTypes mask = InputLockMaskFor(rewatch);", far);
        }

        private static string SourceRoot()
        {
            return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
        }

        // ------------------------------------------------------------------ the session

        [Fact]
        public void Session_NotWatching_RefusesTheJump()
        {
            RewatchSession.SetStateForTesting(RewatchState.Ending, "tree-1", "rec-a");
            ut = 1000.0;
            string refusal = RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "orbit", TargetUT = 2000.0 });
            Assert.Equal(RewatchJumpDrive.RefusedNotWatching, refusal);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Jump refused reason=jump-not-watching"));
            Assert.False(RewatchSession.IsJumpPending);
        }

        [Fact]
        public void Session_PassedTarget_IsRefused()
        {
            Watching();
            ut = 1999.0;
            Assert.Equal(RewatchJumpDrive.RefusedPassed,
                RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "orbit", TargetUT = 2000.0 }));
        }

        // catches: the jump started inside the GUI press, a ladder that overshoots, or arrival not
        // at 1x; and the start's one screen message.
        [Fact]
        public void Session_JumpWarpsAndArrivesAt1x_WithinOneSecond()
        {
            Watching();
            ut = 1000.0;
            var req = new RewatchJumpRequest
            {
                RowKey = "descent", Label = "Descent", Body = "Mun", RowUT = 1e6 + 10.0, TargetUT = 1e6,
                LeadSeconds = 10.0, Source = "profile",
            };
            Assert.Null(RewatchSession.RequestJump(req));
            Assert.True(RewatchSession.IsJumpPending);
            Assert.NotEqual(RewatchJumpOutcome.Running, RewatchSession.LastJumpOutcome);
            Assert.Empty(requests);
            int frames = 0;
            while (RewatchSession.LastJumpOutcome != RewatchJumpOutcome.Arrived && frames < 100000)
            {
                Frame();
                frames++;
            }
            Assert.Equal(RewatchJumpOutcome.Arrived, RewatchSession.LastJumpOutcome);
            Assert.Equal(0, warpIndex);
            Assert.True(Math.Abs(RewatchSession.LastJumpErrorSeconds) < 1.0, RewatchSession.LastJumpErrorSeconds.ToString());
            Assert.True(RewatchSession.LastJumpArrivedUT <= 1e6 + 0.05);
            Assert.Equal(100000.0, RewatchSession.LastJumpMaxRate);
            Assert.Contains(7, requests);
            Assert.Single(screenMessages.Where(m => m.StartsWith("Warping to Descent (Mun), T+", StringComparison.Ordinal)));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Jump start row=descent") && l.Contains("targetUT=1000000.0"));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Jump ladder requested=7"));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Jump arrived row=descent") && l.Contains("errS="));
            // About 24 real seconds for 1e6 game seconds: 1 s easing up, about 9 s at 100000x,
            // six rungs of 2 s each and the last ease to 1x.
            Assert.True(realNow < 40f, "realS=" + realNow);
        }

        // catches: a jump that never reaches the top rung, skips or revisits a rung on its way
        // down, holds a rung much longer or shorter than stock's 1 s ease plus the 1 s hold, sets a
        // step instantly, or lands off target or above 1x.
        [Fact]
        public void Session_JumpFromFarAway_ReachesTheTop_StepsDownEveryRung_ArrivesAt1xOnTarget()
        {
            Watching();
            ut = 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "far", TargetUT = 2e6, RowUT = 2e6 }));
            for (int f = 0; f < 100000 && RewatchSession.LastJumpOutcome != RewatchJumpOutcome.Arrived; f++)
                Frame();
            Assert.Equal(RewatchJumpOutcome.Arrived, RewatchSession.LastJumpOutcome);
            Assert.Equal(0, warpIndex);
            // The arrival (0.25 s before the target) comes in the last moments of the final ease
            // to 1x; the ease then ends about at the target.
            Assert.InRange(LiveRate(), 1.0, 2.0);
            double oneXUT = double.NaN;
            for (int f = 0; f < 100 && double.IsNaN(oneXUT); f++)
            {
                if (LiveRate() <= RewatchDecisions.OneXRate)
                    oneXUT = ut;
                else
                    Frame();
            }
            Assert.Equal(8, requests.Count);
            Assert.Equal(new[] { 7, 6, 5, 4, 3, 2, 1, 0 }, requests.ToArray());
            // The climb is instant (owner 2026-12-19), every step down eased.
            Assert.True(instants[0]);
            Assert.All(instants.Skip(1), instant => Assert.False(instant));
            // 100000x -> 10000x -> 1000x ease straight on (no hold above 1000x); from 1000x down
            // each rung holds a second after its ease.
            Assert.InRange(requestReals[2] - requestReals[1], 0.95f, 1.3f);
            for (int k = 3; k < requestReals.Count; k++)
                Assert.InRange(requestReals[k] - requestReals[k - 1], 1.8f, 2.25f);
            // 1x reached about at the target, then the arrival within the tolerance.
            Assert.InRange(2e6 - oneXUT, -0.1, 0.25);
            Assert.True(Math.Abs(RewatchSession.LastJumpErrorSeconds) < RewatchJumpDrive.ArrivalToleranceSeconds,
                RewatchSession.LastJumpErrorSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(100000.0, RewatchSession.LastJumpMaxRate);
            Assert.Contains(logLines, l => l.Contains("Jump ladder requested=6") && l.Contains("instant=false"));
            // The whole jump: (2e6 - 65320) / 1e5 = 19.3 s at the top, then two 1 s eases and five
            // eased and held rungs of 2 s, about 31.5 s (about 34.5 s with every rung held).
            string arrived = logLines.Last(l => l.Contains("Jump arrived"));
            int at = arrived.IndexOf("realS=", StringComparison.Ordinal) + "realS=".Length;
            double realS = double.Parse(arrived.Substring(at).Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(realS, 30.5, 32.5);
        }

        // catches: a seam crossed above the cap rung (or with the ease from 1000x far from done),
        // the seams not counted, or a step set instantly.
        [Fact]
        public void Session_CrossesEverySeamAtTheCap()
        {
            Watching();
            ut = 1000.0;
            RewatchSession.JumpSeamsForTesting = () => new List<double> { 300000.0, 600000.0 };
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "r", TargetUT = 1e6, RowUT = 1e6 }));
            double maxRungAtSeam = 0;
            double maxLiveAtSeam = 0;
            for (int f = 0; f < 100000 && RewatchSession.LastJumpOutcome != RewatchJumpOutcome.Arrived; f++)
            {
                double before = ut;
                double live = 0;
                RewatchSession.Tick();
                live = LiveRate();
                ut += live * 0.02;
                realNow += 0.02f;
                foreach (double seam in new[] { 300000.0, 600000.0 })
                    if (before <= seam && ut >= seam)
                    {
                        maxRungAtSeam = Math.Max(maxRungAtSeam, Rails[warpIndex]);
                        maxLiveAtSeam = Math.Max(maxLiveAtSeam, live);
                    }
            }
            Assert.Equal(RewatchJumpOutcome.Arrived, RewatchSession.LastJumpOutcome);
            Assert.True(maxRungAtSeam <= RewatchJumpDrive.SeamRateCap, "rung at a seam " + maxRungAtSeam);
            // The descent to the cap ends SeamLeadSeconds before the seam, so the successor's
            // 120 s build window runs at the cap: the live rate at the seam is the cap itself.
            Assert.True(maxLiveAtSeam <= RewatchJumpDrive.SeamRateCap + 0.01, "live rate at a seam " + maxLiveAtSeam);
            Assert.Equal(2, RewatchSession.LastJumpSeamsCrossed);
            // Every step up is instant and every step down eased, and the jump went above the cap
            // between seams.
            for (int k = 0; k < requests.Count; k++)
            {
                bool up = k == 0 || requests[k] > requests[k - 1];
                Assert.Equal(up, instants[k]);
            }
            Assert.Contains(7, requests);
        }

        [Fact]
        public void Session_AWarpKeyCancels_AndLeavesTheRate()
        {
            Watching();
            ut = 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "r", TargetUT = 1e6, RowUT = 1e6 }));
            for (int f = 0; f < 200; f++)
                Frame();
            int before = warpIndex;
            Assert.True(before > 0);
            warpKey = true;
            Frame();
            Assert.Equal(RewatchJumpOutcome.Cancelled, RewatchSession.LastJumpOutcome);
            Assert.Equal("warp-key", RewatchSession.LastJumpCancelReason);
            Assert.NotEqual(RewatchJumpOutcome.Running, RewatchSession.LastJumpOutcome);
            Assert.Contains(logLines, l => l.Contains("Jump cancelled reason=warp-key"));
            int count = requests.Count;
            warpKey = false;
            Frame();
            Assert.Equal(count, requests.Count);
        }

        // catches: a press of a stock warp control (the gauge, the alarm app's warp) not ending the
        // jump, or ending it with the rate dropped (the player's choice stays).
        [Fact]
        public void Session_AStockWarpControlCancels_AndLeavesTheRate()
        {
            Watching();
            ut = 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "r", TargetUT = 1e6, RowUT = 1e6 }));
            for (int f = 0; f < 200; f++)
                Frame();
            Assert.True(warpIndex > 0);
            // The gauge's click handler: the patch notes it, then stock sets the clicked rung.
            RewatchSession.NotePlayerWarpControl(RewatchJumpWarpControlPatch.SourceFor("ClickTimewarp3"));
            warpIndex = 3;
            int count = requests.Count;
            Frame();
            Assert.Equal(RewatchJumpOutcome.Cancelled, RewatchSession.LastJumpOutcome);
            Assert.Equal("warp-control", RewatchSession.LastJumpCancelReason);
            Assert.Equal(3, warpIndex);
            Assert.Equal(count, requests.Count);
            Assert.Contains(logLines, l => l.Contains("stopped by the player's stock warp control source=gauge-3"));
            // Not running: a later note is ignored.
            RewatchSession.NotePlayerWarpControl("gauge-1");
            Frame();
            Assert.Equal(count, requests.Count);
        }

        // catches: the 1,000,000x cap read by rung index (ladders differ: stock's tops at
        // 100000x at index 7, BetterTimeWarp's reaches 1e6 at index 6), or the cap missing.
        [Fact]
        public void CeilingIndexFor_CapsTheJumpAt1e6_ByRate()
        {
            Assert.Equal(1e6, RewatchJumpDrive.MaxJumpRate);
            Assert.Equal(7, RewatchJumpDrive.CeilingIndexFor(Rails));
            float[] betterTimeWarp = { 1f, 10f, 100f, 1000f, 10000f, 100000f, 1000000f, 10000000f };
            Assert.Equal(6, RewatchJumpDrive.CeilingIndexFor(betterTimeWarp));
            float[] fiveStep = { 1f, 5f, 25f, 125f, 625f, 3125f, 15625f, 78125f, 390625f, 1953125f };
            Assert.Equal(8, RewatchJumpDrive.CeilingIndexFor(fiveStep));
            Assert.Equal(0, RewatchJumpDrive.CeilingIndexFor(null));
        }

        // catches: a long jump on a warp mod's ladder climbing to 1e7 (one frame then covers
        // several orbits of a small moon).
        [Fact]
        public void Session_ALongJumpOnAModLadder_StopsAt1e6()
        {
            float[] betterTimeWarp = { 1f, 10f, 100f, 1000f, 10000f, 100000f, 1000000f, 10000000f };
            RewatchSession.WarpRatesForTesting = () => betterTimeWarp;
            RewatchSession.SetWarpRateForTesting = (i, instant) =>
            {
                requests.Add(i);
                instants.Add(instant);
                requestReals.Add(realNow);
                easeTo = -1;
                warpIndex = i;
            };
            RewatchSession.WarpRateForTesting = () => betterTimeWarp[warpIndex];
            Watching();
            ut = 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "r", TargetUT = 3e7, RowUT = 3e7 }));
            for (int f = 0; f < 200000 && RewatchSession.LastJumpOutcome != RewatchJumpOutcome.Arrived; f++)
            {
                RewatchSession.Tick();
                ut += betterTimeWarp[warpIndex] * 0.02;
                realNow += 0.02f;
            }
            Assert.Equal(RewatchJumpOutcome.Arrived, RewatchSession.LastJumpOutcome);
            Assert.Equal(6, requests[0]);
            Assert.DoesNotContain(7, requests);
            Assert.Equal(1000000.0, RewatchSession.LastJumpMaxRate);
        }

        // catches: a stock warp control the patch no longer resolves (a renamed handler would read
        // as a stock limit and the jump would fight the player), or a source token that drifts.
        [Fact]
        public void WarpControlPatch_ResolvesEveryStockControl_AndNamesItsSource()
        {
            var methods = RewatchJumpWarpControlPatch.ResolveTargetMethodsForTesting();
            Assert.Equal(RewatchJumpWarpControlPatch.GaugeButtonCount + 2, methods.Count);
            var names = methods.Select(m => m.DeclaringType.Name + "." + m.Name).ToList();
            for (int i = 0; i < RewatchJumpWarpControlPatch.GaugeButtonCount; i++)
                Assert.Contains("UITimeWarpController.ClickTimewarp" + i, names);
            Assert.Contains("TimeWarp.WarpTo", names);
            Assert.Contains("AlarmClockUIFrame.OnWarpTo", names);
            Assert.Equal("gauge-0", RewatchJumpWarpControlPatch.SourceFor("ClickTimewarp0"));
            Assert.Equal("gauge-7", RewatchJumpWarpControlPatch.SourceFor("ClickTimewarp7"));
            Assert.Equal("warp-to", RewatchJumpWarpControlPatch.SourceFor("WarpTo"));
            Assert.Equal("alarm-app-warp", RewatchJumpWarpControlPatch.SourceFor("OnWarpTo"));
            Assert.Equal("unknown", RewatchJumpWarpControlPatch.SourceFor(null));
        }

        // catches (review of PR 3346): a retarget mid-ease holding for the ease because the lower
        // rung fits, while the live rate is still near the rung above; the next frame overshoots.
        [Fact]
        public void Session_ARetargetMidEase_StepsDownInstantly_AndArrives()
        {
            Watching();
            ut = 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "r", TargetUT = 2e6, RowUT = 2e6 }));
            for (int f = 0; f < 100000 && !(requests.Count == 2 && requests[0] == 7 && requests[1] == 6); f++)
                Frame();
            Assert.Equal(new[] { 7, 6 }, requests.ToArray());
            for (int f = 0; f < 5; f++)
                Frame();
            Assert.True(LiveRate() > 50000.0, "the ease from 100000x into 10000x still runs");
            double target = ut + 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "n", TargetUT = target, RowUT = target }));
            for (int f = 0; f < 100000 && RewatchSession.LastJumpOutcome == RewatchJumpOutcome.Running; f++)
                Frame();
            Assert.Equal(RewatchJumpOutcome.Arrived, RewatchSession.LastJumpOutcome);
            Assert.True(Math.Abs(RewatchSession.LastJumpErrorSeconds) < RewatchJumpDrive.ArrivalToleranceSeconds,
                "error " + RewatchSession.LastJumpErrorSeconds);
            Assert.True(instants[2], "the first step after the retarget is the instant one");
        }

        // catches: a jump pressed while the player's own stock step-down still eases (live rate
        // near the rung above) waiting for that ease and overshooting a near row.
        [Fact]
        public void Session_AJumpPressedDuringThePlayersOwnEase_Arrives()
        {
            Watching();
            ut = 1000.0;
            // The player had 100000x and stepped down to 10000x on stock's gauge: stock eases.
            warpIndex = 6;
            easeTo = 6;
            easeFrom = Rails[7];
            easeStart = realNow;
            for (int f = 0; f < 5; f++)
                Frame();
            Assert.True(LiveRate() > 50000.0, "the player's ease still runs");
            double target = ut + 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "n", TargetUT = target, RowUT = target }));
            Frame();
            for (int f = 0; f < 100000 && RewatchSession.LastJumpOutcome == RewatchJumpOutcome.Running; f++)
                Frame();
            Assert.Equal(RewatchJumpOutcome.Arrived, RewatchSession.LastJumpOutcome);
            Assert.True(Math.Abs(RewatchSession.LastJumpErrorSeconds) < RewatchJumpDrive.ArrivalToleranceSeconds,
                "error " + RewatchSession.LastJumpErrorSeconds);
            Assert.Equal(5, requests[0]);
            Assert.True(instants[0]);
        }

        // catches (review of PR 3346): a jump started while a stock warp-to runs (the map's Warp
        // Here, a maneuver node's Warp): stock's autoWarpTo re-raises the rate every physics tick
        // and the jump's slowdown never holds. The jump cancels it at its start and its retarget.
        [Fact]
        public void Session_ARunningStockWarpTo_IsCancelledAtStartAndRetarget()
        {
            Watching();
            ut = 1000.0;
            bool engaged = true;
            int calls = 0;
            RewatchSession.CancelAutoWarpForTesting = () =>
            {
                calls++;
                bool was = engaged;
                engaged = false;
                return was;
            };
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "r", TargetUT = 2e6, RowUT = 2e6 }));
            Frame();
            Assert.Equal(1, calls);
            Assert.False(engaged);
            Assert.Contains(logLines, l => l.Contains("Jump: cancelled a running stock warp-to at the jump's start"));
            engaged = true;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "n", TargetUT = 1e6, RowUT = 1e6 }));
            Frame();
            Assert.Equal(2, calls);
            Assert.False(engaged);
            Assert.Contains(logLines, l => l.Contains("Jump: cancelled a running stock warp-to at the jump's retarget"));
            Assert.Equal(RewatchJumpOutcome.Running, RewatchSession.LastJumpOutcome);
            // No warp-to running: nothing is logged.
            int cancelLines = logLines.Count(l => l.Contains("cancelled a running stock warp-to"));
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "m", TargetUT = 9e5, RowUT = 9e5 }));
            Frame();
            Assert.Equal(3, calls);
            Assert.Equal(cancelLines, logLines.Count(l => l.Contains("cancelled a running stock warp-to")));
        }

        // catches: a gauge click stock refuses (warp locked, or high warp off) stopping the jump.
        [Fact]
        public void WarpControlPatch_ARefusedGaugeClick_DoesNotCount()
        {
            Assert.True(RewatchJumpWarpControlPatch.CountsAsPlayerWarpControl("gauge-3", true, true));
            Assert.False(RewatchJumpWarpControlPatch.CountsAsPlayerWarpControl("gauge-3", false, true));
            Assert.False(RewatchJumpWarpControlPatch.CountsAsPlayerWarpControl("gauge-0", true, false));
            Assert.True(RewatchJumpWarpControlPatch.CountsAsPlayerWarpControl("warp-to", false, false));
            Assert.True(RewatchJumpWarpControlPatch.CountsAsPlayerWarpControl("alarm-app-warp", false, false));
        }

        // catches: a rate an alarm or a stock limit changed ending the jump (owner 2026-12-19), the
        // jump fighting the change every frame, or never regaining its rung.
        [Fact]
        public void Session_ARateStockChanged_IsPlannedAround_AndTheJumpStillArrives()
        {
            Watching();
            ut = 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "r", TargetUT = 2e6, RowUT = 2e6 }));
            for (int f = 0; f < 100; f++)
                Frame();
            Assert.Equal(7, warpIndex);
            // An alarm's stop: stock sets 1x instantly behind the jump's back.
            warpIndex = 0;
            easeTo = -1;
            int count = requests.Count;
            // The jump waits a quiet second, then asks its rung once.
            for (int f = 0; f < 40; f++)
                Frame();
            Assert.Equal(count, requests.Count);
            Assert.Equal(RewatchJumpOutcome.Running, RewatchSession.LastJumpOutcome);
            for (int f = 0; f < 20; f++)
                Frame();
            Assert.Equal(count + 1, requests.Count);
            Assert.Equal(7, requests[count]);
            Assert.True(instants[count]);
            Assert.Contains(logLines, l => l.Contains("Jump rate moved without the player from=7 to=0"));
            for (int f = 0; f < 100000 && RewatchSession.LastJumpOutcome != RewatchJumpOutcome.Arrived; f++)
                Frame();
            Assert.Equal(RewatchJumpOutcome.Arrived, RewatchSession.LastJumpOutcome);
            Assert.True(Math.Abs(RewatchSession.LastJumpErrorSeconds) < RewatchJumpDrive.ArrivalToleranceSeconds);
        }

        // catches: a stock clamp below the request re-asked every Update (each request fires stock's
        // rate-change event and Parsek's background checkpoints).
        [Fact]
        public void Session_AClampBelowTheRequest_IsAskedOnce()
        {
            Watching();
            ut = 1000.0;
            // Stock grants at most 10000x (an altitude limit, say).
            RewatchSession.SetWarpRateForTesting = (i, instant) =>
            {
                requests.Add(i);
                instants.Add(instant);
                requestReals.Add(realNow);
                easeTo = -1;
                warpIndex = Math.Min(i, 6);
            };
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "r", TargetUT = 1e7, RowUT = 1e7 }));
            for (int f = 0; f < 500; f++)
                Frame();
            Assert.Single(requests);
            Assert.Equal(7, requests[0]);
            Assert.Equal(6, warpIndex);
            Assert.Equal(RewatchJumpOutcome.Running, RewatchSession.LastJumpOutcome);
            Assert.Contains(logLines, l => l.Contains("Jump ladder granted lower requested=7 applied=6"));
        }

        [Fact]
        public void Session_AnotherRowRetargets_TheStopCancels()
        {
            Watching();
            ut = 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "a", TargetUT = 1e6, RowUT = 1e6 }));
            Frame();
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "b", TargetUT = 2e6, RowUT = 2e6 }));
            RewatchJumpFacts facts = RewatchSession.ReadJumpFacts("tree-1");
            Assert.Equal("b", facts.TargetRowKey);
            Frame();
            Assert.Equal("b", RewatchSession.RunningJump.RowKey);
            Assert.Contains(logLines, l => l.Contains("Jump retarget row=b"));
            for (int f = 0; f < 200; f++)
                Frame();
            Assert.True(warpIndex > 0);
            RewatchSession.RequestCancelJump("profile-stop");
            Frame();
            Assert.Equal(RewatchJumpOutcome.Cancelled, RewatchSession.LastJumpOutcome);
            Assert.Equal("profile-stop", RewatchSession.LastJumpCancelReason);
            // The `x` stops the warp: back to 1x, not left at the rate the jump set.
            Assert.Equal(0, warpIndex);
            Assert.Contains(logLines, l => l.Contains("Jump cancelled reason=profile-stop") && l.Contains("time warp back to 1x"));
        }

        // catches: a retarget that cannot start leaving the running jump's top rate on.
        [Fact]
        public void Session_ARetargetThatCannotStart_DropsTo1x()
        {
            Watching();
            ut = 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "a", TargetUT = 1e7, RowUT = 1e7 }));
            for (int f = 0; f < 200; f++)
                Frame();
            Assert.True(warpIndex > 0);
            // Ahead of the clock when pressed, behind it by the next Update at this rate.
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "b", TargetUT = ut + 3, RowUT = ut + 3 }));
            ut += 10;
            Frame();
            Assert.Equal(RewatchJumpOutcome.Cancelled, RewatchSession.LastJumpOutcome);
            Assert.StartsWith("retarget-", RewatchSession.LastJumpCancelReason);
            Assert.Equal(0, warpIndex);
        }

        // catches: the ladder driving stock's physics warp (clamped at 4x, never arriving).
        [Fact]
        public void Session_PhysicsWarpAtThePress_GoesTo1xAndWaitsForRails()
        {
            bool low = true;
            RewatchSession.LowWarpModeForTesting = () => low;
            Watching();
            ut = 1000.0;
            warpIndex = 2;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "a", TargetUT = 1e6, RowUT = 1e6 }));
            Frame();
            Assert.Equal(0, warpIndex);
            Frame();
            Assert.Equal(0, warpIndex);
            Assert.Equal(RewatchJumpOutcome.Running, RewatchSession.LastJumpOutcome);
            low = false;
            for (int f = 0; f < 50; f++)
                Frame();
            Assert.True(warpIndex > 2);
        }

        [Fact]
        public void Session_EndingCancelsARunningJump()
        {
            Watching();
            ut = 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "a", TargetUT = 1e6, RowUT = 1e6 }));
            Frame();
            RewatchSession.RequestEnd(RewatchLeaveReason.MissionEnded);
            Frame();
            Assert.Equal(RewatchJumpOutcome.Cancelled, RewatchSession.LastJumpOutcome);
            Assert.Equal("state-Ending", RewatchSession.LastJumpCancelReason);
        }

        // catches: the cells drawn in another mission's Profile, or outside the visit.
        [Fact]
        public void Facts_OnlyForTheRewatchedTree()
        {
            Watching("tree-1");
            ut = 1234.0;
            Assert.True(RewatchSession.ReadJumpFacts("tree-1").InVisit);
            Assert.True(RewatchSession.ReadJumpFacts("tree-1").Watching);
            Assert.Equal("rec-b", RewatchSession.ReadJumpFacts("tree-1").WatchedRecordingId);
            Assert.False(RewatchSession.ReadJumpFacts("tree-2").InVisit);
            RewatchSession.SetStateForTesting(RewatchState.Idle, null, null);
            Assert.False(RewatchSession.ReadJumpFacts("tree-1").InVisit);
        }

        // ------------------------------------------------------------------ the seam

        [Theory]
        [InlineData("next", null, null, null)]
        [InlineData("last", null, null, null)]
        [InlineData(null, "L1/phase/3", null, null)]
        [InlineData(null, null, "1234.5", null)]
        [InlineData(null, null, null, TestCommandRewatch.JumpTargetMissingReason)]
        [InlineData("next", "k", null, TestCommandRewatch.JumpTargetAmbiguousReason)]
        [InlineData("first", null, null, TestCommandRewatch.ToInvalidReason)]
        [InlineData(null, "  ", null, TestCommandRewatch.RowNotFoundReason)]
        [InlineData(null, null, "soon", TestCommandRewatch.UtInvalidReason)]
        [InlineData(null, null, "NaN", TestCommandRewatch.UtInvalidReason)]
        public void Seam_ParsesTheJumpsTarget(string to, string row, string utArg, string expected)
        {
            string reason = TestCommandRewatch.TryParseArgs("jump", null, null, null, to, row, utArg,
                out TestCommandRewatch.Args args);
            Assert.Equal(expected, reason);
            if (expected == null)
                Assert.Equal(RewatchOp.Jump, args.Op);
        }

        [Fact]
        public void Seam_OtherOpsDoNotReadTheJumpsKeys()
        {
            Assert.Equal(TestCommandRewatch.ArgUnreadReason,
                TestCommandRewatch.TryParseArgs("status", null, null, null, "next", null, null, out _));
            Assert.Equal(TestCommandRewatch.ArgUnreadReason,
                TestCommandRewatch.TryParseArgs("jump", "latest", null, null, "next", null, null, out _));
            Assert.Null(TestCommandRewatch.TryParseArgs("status", null, null, null, out _));
        }

        [Fact]
        public void Seam_ResolvesNextLastRowAndUt()
        {
            List<MissionProfileRow> rows = Rows();
            TestCommandRewatch.TryParseArgs("jump", null, null, null, "last", null, null, out var last);
            Assert.Null(TestCommandRewatch.ResolveJump(last, rows, 1000.0, out RewatchJumpRequest r));
            Assert.Equal("touch", r.RowKey);
            Assert.Equal("seam", r.Source);
            TestCommandRewatch.TryParseArgs("jump", null, null, null, null, "end", null, out var endRow);
            Assert.Equal(TestCommandRewatch.RowNotFoundReason, TestCommandRewatch.ResolveJump(endRow, rows, 1000.0, out _));
            TestCommandRewatch.TryParseArgs("jump", null, null, null, "next", null, null, out var next);
            Assert.Equal(TestCommandRewatch.NoLaterRowReason, TestCommandRewatch.ResolveJump(next, rows, 5200.0, out _));
            Assert.Equal(TestCommandRewatch.NoProfileReason, TestCommandRewatch.ResolveJump(next, null, 0.0, out _));
            TestCommandRewatch.TryParseArgs("jump", null, null, null, null, null, "4000", out var u);
            Assert.Null(TestCommandRewatch.ResolveJump(u, null, 0.0, out RewatchJumpRequest ur));
            Assert.Equal(4000.0, ur.TargetUT);
            Assert.Equal(0.0, ur.LeadSeconds);
        }

        [Theory]
        [InlineData(false, (int)RewatchJumpOutcome.None, true, true, 1.0, (int)RewatchCompletion.KeepWaiting)]
        [InlineData(false, (int)RewatchJumpOutcome.None, false, true, 1.0, (int)RewatchCompletion.CompleteFailed)]
        [InlineData(false, (int)RewatchJumpOutcome.None, true, true, 11.0, (int)RewatchCompletion.CompleteFailed)]
        [InlineData(true, (int)RewatchJumpOutcome.Running, false, true, 30.0, (int)RewatchCompletion.KeepWaiting)]
        [InlineData(true, (int)RewatchJumpOutcome.Running, false, false, 30.0, (int)RewatchCompletion.CompleteFailed)]
        [InlineData(true, (int)RewatchJumpOutcome.Arrived, false, true, 30.0, (int)RewatchCompletion.CompleteOk)]
        [InlineData(true, (int)RewatchJumpOutcome.Cancelled, false, true, 30.0, (int)RewatchCompletion.CompleteFailed)]
        public void Seam_JumpCompletion(bool started, int outcome, bool pending, bool inVisit, double elapsed, int expected)
        {
            Assert.Equal((RewatchCompletion)expected, TestCommandRewatch.DecideJumpCompletion(started,
                (RewatchJumpOutcome)outcome, pending, inVisit, elapsed));
        }

        [Fact]
        public void Seam_JumpPayloadIsInvariant()
        {
            System.Globalization.CultureInfo saved = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                string text = TestCommandRewatch.FormatPayload(TestCommandRewatch.BuildJumpPayload("L1/p 3", 1000.5,
                    10.25, 1000.4, -0.1, 100000, 2, "rec"));
                Assert.Equal("row=L1/p_3 targetUT=1000.5 fromUT=10.25 ut=1000.4 errS=-0.1 maxRate=100000 seams=2 watched=rec",
                    text);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // catches: the seam's row pick building another request than the row's `>` (owner ruling
        // 2026-12-02: the test commands do what the Profile window's buttons do).
        [Fact]
        public void Seam_RowPick_IsTheButtonsRequest_ButForTheSource()
        {
            List<MissionProfileRow> rows = Rows();
            TestCommandRewatch.TryParseArgs("jump", null, null, null, null, "descent", null, out var args);
            Assert.Null(TestCommandRewatch.ResolveJump(args, rows, 1000.0, "L1", out RewatchJumpRequest seam));
            RewatchJumpRequest button = RewatchJumpRows.BuildRequest(rows, rows[5], "profile");
            Assert.Equal("seam", seam.Source);
            Assert.Equal(button.RowKey, seam.RowKey);
            Assert.Equal(button.Label, seam.Label);
            Assert.Equal(button.Body, seam.Body);
            Assert.Equal(button.RowUT, seam.RowUT);
            Assert.Equal(button.TargetUT, seam.TargetUT);
            Assert.Equal(button.LeadSeconds, seam.LeadSeconds);
        }

        // catches: the jump's reply timing read by another op, a bad value taken as arrive, or
        // await=start changing the press (only the reply moment moves).
        [Theory]
        [InlineData("jump", null, null, false)]
        [InlineData("jump", "arrive", null, false)]
        [InlineData("jump", "start", null, true)]
        [InlineData("jump", "Start", TestCommandRewatch.AwaitInvalidReason, false)]
        [InlineData("jump", "", TestCommandRewatch.AwaitInvalidReason, false)]
        [InlineData("status", "start", TestCommandRewatch.ArgUnreadReason, false)]
        [InlineData("jumpstop", "start", TestCommandRewatch.ArgUnreadReason, false)]
        [InlineData("profile", "arrive", TestCommandRewatch.ArgUnreadReason, false)]
        [InlineData("jumps", "start", TestCommandRewatch.OpInvalidReason, false)]
        public void Seam_ParsesTheJumpsAwait(string op, string awaitArg, string expected, bool awaitStart)
        {
            string to = op == "jump" ? "next" : null;
            string reason = TestCommandRewatch.TryParseArgs(op, null, null, null, to, null, null, null, awaitArg,
                out TestCommandRewatch.Args args);
            Assert.Equal(expected, reason);
            if (expected == null)
            {
                Assert.Equal(awaitStart, args.AwaitStart);
                Assert.Equal("next", args.To);
            }
            Assert.Contains(TestCommandRewatch.AwaitKey, TestCommandRewatch.ArgKeys);
            Assert.Equal(new[] { "arrive", "start" }, TestCommandRewatch.AwaitValues);
        }

        [Fact]
        public void Seam_AwaitStart_ResolvesTheSameRequest()
        {
            List<MissionProfileRow> rows = Rows();
            TestCommandRewatch.TryParseArgs("jump", null, null, null, null, "descent", null, null, null, out var plain);
            TestCommandRewatch.TryParseArgs("jump", null, null, null, null, "descent", null, null, "start", out var early);
            Assert.Null(TestCommandRewatch.ResolveJump(plain, rows, 1000.0, "L1", out RewatchJumpRequest a));
            Assert.Null(TestCommandRewatch.ResolveJump(early, rows, 1000.0, "L1", out RewatchJumpRequest b));
            Assert.Equal(a.RowKey, b.RowKey);
            Assert.Equal(a.TargetUT, b.TargetUT);
            Assert.Equal(a.Source, b.Source);
        }

        [Theory]
        [InlineData(false, (int)RewatchJumpOutcome.None, true, true, 1.0, 0, (int)RewatchCompletion.KeepWaiting)]
        [InlineData(false, (int)RewatchJumpOutcome.None, false, true, 1.0, 0, (int)RewatchCompletion.CompleteFailed)]
        [InlineData(false, (int)RewatchJumpOutcome.None, true, true, 11.0, 0, (int)RewatchCompletion.CompleteFailed)]
        [InlineData(true, (int)RewatchJumpOutcome.Running, false, true, 1.0, 0, (int)RewatchCompletion.KeepWaiting)]
        [InlineData(true, (int)RewatchJumpOutcome.Running, false, true, 1.0, 1, (int)RewatchCompletion.CompleteOk)]
        [InlineData(true, (int)RewatchJumpOutcome.Running, false, false, 1.0, 3, (int)RewatchCompletion.CompleteFailed)]
        [InlineData(true, (int)RewatchJumpOutcome.Arrived, false, true, 1.0, 0, (int)RewatchCompletion.CompleteOk)]
        [InlineData(true, (int)RewatchJumpOutcome.Cancelled, false, true, 1.0, 0, (int)RewatchCompletion.CompleteFailed)]
        [InlineData(true, (int)RewatchJumpOutcome.Cancelled, false, true, 1.0, 4, (int)RewatchCompletion.CompleteFailed)]
        public void Seam_JumpStartCompletion(bool started, int outcome, bool pending, bool inVisit, double elapsed,
            int rateIndex, int expected)
        {
            Assert.Equal((RewatchCompletion)expected, TestCommandRewatch.DecideJumpStartCompletion(started,
                (RewatchJumpOutcome)outcome, pending, inVisit, elapsed, rateIndex));
        }

        // catches: await=start answering before the ladder's first rung, i.e. with nothing to stop.
        [Fact]
        public void Session_AwaitStart_AnswersOnceTheJumpRunsAbove1x()
        {
            Watching();
            ut = 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "a", TargetUT = 1e6, RowUT = 1e6 }));
            Func<RewatchCompletion> poll = () => TestCommandRewatch.DecideJumpStartCompletion(
                RewatchSession.JumpCount > 0, RewatchSession.LastJumpOutcome, RewatchSession.IsJumpPending, true, 0.5,
                RewatchSession.CurrentWarpRateIndex);
            Assert.Equal(RewatchCompletion.KeepWaiting, poll());
            int frames = 0;
            while (poll() == RewatchCompletion.KeepWaiting && frames < 1000)
            {
                Frame();
                frames++;
            }
            Assert.Equal(RewatchCompletion.CompleteOk, poll());
            Assert.Equal(RewatchJumpOutcome.Running, RewatchSession.LastJumpOutcome);
            Assert.True(RewatchSession.CurrentWarpRate > 1f);
            // The x can now be pressed mid-jump.
            Assert.Null(TestCommandRewatch.TryPressJumpStop(RewatchSession.ReadJumpFacts("tree-1")));
        }

        [Fact]
        public void Seam_JumpStartPayloadIsInvariant()
        {
            System.Globalization.CultureInfo saved = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.Equal("row=L1/p_3 targetUT=1000.5 fromUT=10.25 ut=20.75 rate=5 seams=0 started=true outcome=Running",
                    TestCommandRewatch.FormatPayload(TestCommandRewatch.BuildJumpStartPayload("L1/p 3", 1000.5, 10.25,
                        20.75, 5f, 0, RewatchJumpOutcome.Running)));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // ------------------------------------------------------------------ the seam: op=profile

        [Theory]
        [InlineData(null, (int)RewatchProfileShow.Toggle, null)]
        [InlineData("toggle", (int)RewatchProfileShow.Toggle, null)]
        [InlineData("open", (int)RewatchProfileShow.Open, null)]
        [InlineData("close", (int)RewatchProfileShow.Close, null)]
        [InlineData("Open", 0, TestCommandRewatch.ShowInvalidReason)]
        [InlineData("", 0, TestCommandRewatch.ShowInvalidReason)]
        public void Seam_ParsesTheProfileShow(string show, int expectedShow, string expected)
        {
            string reason = TestCommandRewatch.TryParseArgs("profile", null, null, null, null, null, null, show,
                out TestCommandRewatch.Args args);
            Assert.Equal(expected, reason);
            Assert.Equal(RewatchOp.Profile, args.Op);
            if (expected == null)
                Assert.Equal((RewatchProfileShow)expectedShow, args.Show);
        }

        // catches: a key read by an op that ignores it (a spec would believe it was honoured).
        [Fact]
        public void Seam_ProfileAndJumpStopReadOnlyTheirKeys()
        {
            Assert.Null(TestCommandRewatch.TryParseArgs("jumpstop", null, null, null, null, null, null, null,
                out TestCommandRewatch.Args stop));
            Assert.Equal(RewatchOp.JumpStop, stop.Op);
            Assert.Equal(TestCommandRewatch.ArgUnreadReason,
                TestCommandRewatch.TryParseArgs("jumpstop", null, null, null, null, null, null, "open", out _));
            Assert.Equal(TestCommandRewatch.ArgUnreadReason,
                TestCommandRewatch.TryParseArgs("jumpstop", "latest", null, null, null, null, null, null, out _));
            Assert.Equal(TestCommandRewatch.ArgUnreadReason,
                TestCommandRewatch.TryParseArgs("jumpstop", null, null, null, "next", null, null, null, out _));
            Assert.Equal(TestCommandRewatch.ArgUnreadReason,
                TestCommandRewatch.TryParseArgs("profile", null, "cycle", null, null, null, null, null, out _));
            Assert.Equal(TestCommandRewatch.ArgUnreadReason,
                TestCommandRewatch.TryParseArgs("profile", null, null, null, null, "descent", null, "open", out _));
            Assert.Equal(TestCommandRewatch.ArgUnreadReason,
                TestCommandRewatch.TryParseArgs("status", null, null, null, null, null, null, "open", out _));
            Assert.Equal(TestCommandRewatch.ArgUnreadReason,
                TestCommandRewatch.TryParseArgs("jump", null, null, null, "next", null, null, "open", out _));
            Assert.Equal(TestCommandRewatch.OpInvalidReason,
                TestCommandRewatch.TryParseArgs("profiles", null, null, null, null, null, null, "open", out _));
            Assert.Contains("profile", TestCommandRewatch.OpValues);
            Assert.Contains("jumpstop", TestCommandRewatch.OpValues);
            Assert.Contains(TestCommandRewatch.ShowKey, TestCommandRewatch.ArgKeys);
            Assert.Equal(new[] { "open", "close", "toggle" }, TestCommandRewatch.ShowValues);
        }

        // catches: op=profile acting where F does not (or refusing where F acts): its gate is the
        // key's own predicate with no text field focused.
        [Theory]
        [InlineData((int)RewatchState.Idle, TestCommandRewatch.NotActiveReason)]
        [InlineData((int)RewatchState.Entering, TestCommandRewatch.NotWatchingReason)]
        [InlineData((int)RewatchState.Watching, null)]
        [InlineData((int)RewatchState.Ending, TestCommandRewatch.NotWatchingReason)]
        [InlineData((int)RewatchState.Restoring, TestCommandRewatch.NotWatchingReason)]
        public void Seam_ProfileGate_IsTheFKeysPredicate(int state, string expected)
        {
            Assert.Equal(expected, TestCommandRewatch.ProfileRefusal((RewatchState)state));
            Assert.Equal(RewatchJumpDrive.FKeyTogglesProfile((RewatchState)state, false),
                TestCommandRewatch.ProfileRefusal((RewatchState)state) == null);
        }

        [Theory]
        [InlineData((int)RewatchProfileShow.Toggle, false, true)]
        [InlineData((int)RewatchProfileShow.Toggle, true, true)]
        [InlineData((int)RewatchProfileShow.Open, false, true)]
        [InlineData((int)RewatchProfileShow.Open, true, false)]
        [InlineData((int)RewatchProfileShow.Close, false, false)]
        [InlineData((int)RewatchProfileShow.Close, true, true)]
        public void Seam_ProfileOpenAndCloseAreIdempotentToggles(int show, bool openNow, bool expected)
        {
            Assert.Equal(expected, TestCommandRewatch.ProfileShowNeedsToggle((RewatchProfileShow)show, openNow));
        }

        [Fact]
        public void Seam_ProfilePayload()
        {
            Assert.Equal("open=true toggled=false tree=t1 mission=Mun Express",
                TestCommandRewatch.FormatPayload(TestCommandRewatch.BuildProfilePayload(true, false, "t1", "Mun Express")));
            Assert.Equal("open=false toggled=true tree= mission=",
                TestCommandRewatch.FormatPayload(TestCommandRewatch.BuildProfilePayload(false, true, null, null)));
        }

        // catches: the seam growing its own copy of the F key's toggle, so a lane could pass while
        // the key is broken. The key and op=profile reach one body; only the keyboard read and the
        // text-field focus guard stay on the key.
        [Fact]
        public void Wiring_TheKeyAndTheSeamShareOneProfileBody()
        {
            string flight = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadAll(SourceRoot()));
            string key = Body(flight, "internal bool ToggleRewatchProfileFromKey()");
            Assert.Contains("RewatchJumpDrive.FKeyTogglesProfile(RewatchSession.State, InputFocusGuard.IsTextFieldFocused())", key);
            Assert.Contains("return ToggleRewatchProfile(\"F\",", key);
            Assert.DoesNotContain("ToggleProfileWindowForRewatch", key);
            string shared = Body(flight, "internal bool ToggleRewatchProfile(string source,");
            Assert.Contains("ui.ToggleProfileWindowForRewatch(", shared);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(flight, @"\.ToggleProfileWindowForRewatch\(").Cast<object>());
            string applier = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(Path.Combine(SourceRoot(), "TestCommands", "ParsekTestCommandAddon.Rewatch.cs")));
            string op = Body(applier, "private void RewatchProfile(TestCommandRewatch.Args args)");
            Assert.Contains("TestCommandRewatch.ProfileRefusal(RewatchSession.State)", op);
            Assert.Contains("flight.ToggleRewatchProfile(\"seam\",", op);
            Assert.DoesNotContain("ToggleProfileWindowForRewatch", applier);
            Assert.DoesNotContain("InputFocusGuard", op);
        }

        // catches: the seam's stop and the row's `x` drifting apart (another reason, another call).
        [Fact]
        public void Wiring_TheWindowsXAndTheSeamShareOneStop()
        {
            string window = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(Path.Combine(SourceRoot(), "UI", "MissionProfileWindowUI.cs")));
            string press = Body(window, "private void PressJumpCell(MissionProfileRow row, RewatchJumpRowState state)");
            Assert.Contains("RewatchJumpRows.PressStop();", press);
            Assert.DoesNotContain("CallRequestCancelJump", window);
            string applier = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(Path.Combine(SourceRoot(), "TestCommands", "ParsekTestCommandAddon.Rewatch.cs")));
            Assert.Contains("TestCommandRewatch.TryPressJumpStop(facts)", applier);
            Assert.Contains("RewatchHooks.CallJumpFacts(RewatchSession.MissionTreeId)", applier);
            Assert.DoesNotContain("CallRequestCancelJump", applier);
            Assert.Equal("profile-stop", RewatchJumpRows.StopReason);
        }

        private static string Body(string text, string signature)
        {
            int start = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "missing: " + signature);
            int open = text.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}' && --depth == 0)
                    return text.Substring(start, i - start + 1);
            }
            return text.Substring(start);
        }

        // ------------------------------------------------------------------ the seam: op=jumpstop

        // catches: the seam's stop leaving the jump's rate on, or stopping with another reason
        // than the `x`'s; and its completion reading that state as done.
        [Fact]
        public void Session_SeamJumpStop_CancelsWithProfileStopAndDropsTo1x()
        {
            Watching();
            ut = 1000.0;
            List<MissionProfileRow> rows = Rows();
            Assert.Null(RewatchSession.RequestJump(RewatchJumpRows.BuildRequest(rows, rows[5], "profile")));
            for (int f = 0; f < 200 && warpIndex == 0; f++)
                Frame();
            Assert.True(warpIndex > 0);
            Assert.True(RewatchSession.IsJumpRunning);
            RewatchJumpFacts facts = RewatchSession.ReadJumpFacts("tree-1");
            Assert.Equal("descent", facts.TargetRowKey);
            Assert.Null(TestCommandRewatch.TryPressJumpStop(facts));
            Assert.True(RewatchSession.IsJumpCancelPending);
            Assert.Equal(RewatchCompletion.KeepWaiting, TestCommandRewatch.DecideJumpStopCompletion(
                !RewatchSession.IsJumpCancelPending && !RewatchSession.IsJumpRunning, true,
                RewatchSession.LastJumpOutcome, RewatchSession.CurrentWarpRateIndex, true));
            Frame();
            Assert.False(RewatchSession.IsJumpCancelPending);
            Assert.False(RewatchSession.IsJumpRunning);
            Assert.Equal(RewatchJumpOutcome.Cancelled, RewatchSession.LastJumpOutcome);
            Assert.Equal("profile-stop", RewatchSession.LastJumpCancelReason);
            Assert.Equal(0, warpIndex);
            Assert.Equal(0, RewatchSession.CurrentWarpRateIndex);
            Assert.Equal(RewatchCompletion.CompleteOk, TestCommandRewatch.DecideJumpStopCompletion(
                true, true, RewatchSession.LastJumpOutcome, RewatchSession.CurrentWarpRateIndex, true));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Jump cancel requested reason=profile-stop"));
            Assert.Contains(logLines, l => l.Contains("Jump cancelled reason=profile-stop") && l.Contains("time warp back to 1x"));
        }

        [Fact]
        public void Session_SeamJumpStop_NothingRunning_IsRefused()
        {
            Watching();
            ut = 1000.0;
            Assert.Equal(TestCommandRewatch.NoRunningJumpReason,
                TestCommandRewatch.TryPressJumpStop(RewatchSession.ReadJumpFacts("tree-1")));
            Assert.False(RewatchSession.IsJumpCancelPending);
            // Another mission's window draws no `x`.
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "a", TargetUT = 1e6, RowUT = 1e6 }));
            Assert.Equal(TestCommandRewatch.NoRunningJumpReason,
                TestCommandRewatch.TryPressJumpStop(RewatchSession.ReadJumpFacts("tree-2")));
            Assert.False(RewatchSession.IsJumpCancelPending);
        }

        // catches: the seam's stop pressing where the window draws no `x` (a jump with no row).
        [Fact]
        public void Session_SeamJumpStop_AJumpWithNoRow_IsRefusedLikeTheWindow()
        {
            Watching();
            ut = 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = null, TargetUT = 1e6, RowUT = 1e6 }));
            RewatchJumpFacts facts = RewatchSession.ReadJumpFacts("tree-1");
            Assert.True(facts.Running);
            Assert.Equal(TestCommandRewatch.NoRunningJumpReason, TestCommandRewatch.TryPressJumpStop(facts));
            Assert.False(RewatchSession.IsJumpCancelPending);
        }

        // catches: a stop of a press still queued reading as a failure (the `x` shows on it too).
        [Fact]
        public void Session_SeamJumpStop_OnAQueuedPress_DropsItBeforeItStarts()
        {
            Watching();
            ut = 1000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = "a", TargetUT = 1e6, RowUT = 1e6 }));
            Assert.False(RewatchSession.IsJumpRunning);
            Assert.Null(TestCommandRewatch.TryPressJumpStop(RewatchSession.ReadJumpFacts("tree-1")));
            Frame();
            Assert.False(RewatchSession.IsJumpPending);
            Assert.False(RewatchSession.IsJumpRunning);
            Assert.Equal(0, RewatchSession.JumpCount);
            Assert.Equal(0, warpIndex);
            Assert.Equal(RewatchCompletion.CompleteOk, TestCommandRewatch.DecideJumpStopCompletion(
                true, false, RewatchSession.LastJumpOutcome, RewatchSession.CurrentWarpRateIndex, true));
        }

        [Theory]
        [InlineData(false, true, (int)RewatchJumpOutcome.Running, 5, true, (int)RewatchCompletion.KeepWaiting)]
        [InlineData(true, true, (int)RewatchJumpOutcome.Cancelled, 0, true, (int)RewatchCompletion.CompleteOk)]
        [InlineData(true, true, (int)RewatchJumpOutcome.Cancelled, 3, true, (int)RewatchCompletion.KeepWaiting)]
        [InlineData(true, true, (int)RewatchJumpOutcome.Arrived, 0, true, (int)RewatchCompletion.CompleteFailed)]
        [InlineData(true, false, (int)RewatchJumpOutcome.None, 0, true, (int)RewatchCompletion.CompleteOk)]
        [InlineData(false, true, (int)RewatchJumpOutcome.Running, 5, false, (int)RewatchCompletion.CompleteFailed)]
        public void Seam_JumpStopCompletion(bool settled, bool wasRunning, int outcome, int rateIndex, bool inVisit,
            int expected)
        {
            Assert.Equal((RewatchCompletion)expected, TestCommandRewatch.DecideJumpStopCompletion(settled, wasRunning,
                (RewatchJumpOutcome)outcome, rateIndex, inVisit));
        }

        [Fact]
        public void Seam_JumpStopPayloadIsInvariant()
        {
            System.Globalization.CultureInfo saved = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.Equal("reason=profile-stop rateIndex=0 ut=12345.25 started=true",
                    TestCommandRewatch.FormatPayload(TestCommandRewatch.BuildJumpStopPayload("profile-stop", 0,
                        12345.25, true)));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }
}
