using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Source gate for the shared hover-help strip's TEXT budget.
    ///
    /// <para><b>Why a budget exists.</b> <see cref="TooltipEchoBox"/> is a permanently
    /// visible box of exactly ONE or TWO wrapped lines (per-window choice): text beyond
    /// that clips, and only the strip's overflow marquee reveals it again over time -
    /// so a sentence that fits its window's budget reads instantly, no scrolling.
    /// The strip spans the window's full content width, so how much text fits is a
    /// property of the WINDOW, not of the control - a sentence that fits the 1556 px
    /// Logistics window clips in the 280 px Settings window.</para>
    ///
    /// <para><b>How the per-file budget is derived.</b> For a window whose first-open
    /// width is <c>W</c> and whose strip is <c>L</c> lines tall: subtract ~20 px of
    /// window chrome (the skin window style's left+right padding) and ~10 px of box
    /// padding, then divide by a deliberately pessimistic ~7 px average character
    /// advance for KSP's default IMGUI label font (~13 px; the real average is nearer
    /// 6.2, so the budget has headroom), and allow L lines:
    /// <c>budget = floor(L * (W - 30) / 7)</c>. Word wrap can only make a line end
    /// EARLY, so this is an upper bound on what L lines hold, which is exactly the
    /// direction a guard wants.</para>
    ///
    /// <para><b>Which windows are single-line.</b> The wide windows whose ENTIRE help
    /// corpus fits one wrapped line at their first-open width - Timeline,
    /// Logistics, Real Spawn Control and Recordings (with the Missions tab it hosts) -
    /// construct their <see cref="TooltipEchoBox"/> with
    /// <see cref="TooltipEchoBox.SingleLine"/> and are budgeted at L=1 below; every other
    /// window keeps the two-line strip. A copy edit that pushes any literal past ITS OWN
    /// window's line count fails here, and a switch of a window's strip height without
    /// re-budgeting its texts fails too.</para>
    ///
    /// <para><b>What this gate covers.</b> Every <c>new GUIContent(label, tooltip)</c>
    /// in the strip-hosting windows whose tooltip argument is a plain string
    /// literal (or a concatenation of them), or a bare identifier naming a same-file
    /// <c>const string</c> whose initializer is such a literal run (the shape long
    /// tooltips use to stay off the draw path, e.g. Logistics'
    /// <c>DormantSectionTooltip</c>) - the population a copy edit can actually
    /// regress. Tooltips assembled at runtime from data (recording names, hold
    /// reasons, in-game test descriptions) cannot be pinned by a source scan; the
    /// pure builders that feed the longest of them are asserted directly below
    /// instead. A parser regression that silently matched nothing would make this
    /// gate vacuous, so each file also pins a minimum literal-tooltip count.
    /// The per-row strip-height column is itself source-checked: each row's declared
    /// line count must match the <c>new TooltipEchoBox(...)</c> argument in the
    /// window it budgets (<c>StripHeightColumn_MatchesTheWindowConstructor</c>).</para>
    ///
    /// <para>Hard newlines are rejected outright: an explicit <c>\n</c> spends one of
    /// the strip's lines regardless of how short the text is, so a two-clause tooltip
    /// with a break in it clips as soon as either clause wraps.</para>
    /// </summary>
    public class TooltipEchoBudgetTests
    {
        /// <summary>
        /// The strip-hosting windows: source path, the window's first-open width in
        /// px, the minimum number of literal GUIContent tooltips the scan must find
        /// in that file (a floor, not a target - raise it only if the parser is
        /// proven), and the strip height that window constructs (1 or 2 lines).
        ///
        /// <para>The narrowest entry is the main window at 250 px, which is also the mod's
        /// entry point: every launcher in it must say what its window is for in about 62
        /// characters. Width is the WINDOW's, never the control's - the strip spans the
        /// content width, so a sentence that fits Logistics clips in the main window.</para>
        /// </summary>
        public static IEnumerable<object[]> StripWindows()
        {
            // Main window: both hosts (ParsekFlight, ParsekKSC) pin GUILayout.Width(250).
            // Margin 0: the floor dropped 8 -> 7 with the removal of the in-Parsek Gloops
            // recorder, whose retired launcher block carried a literal tooltip. The next
            // removal here reds this row on the floor rather than on a copy edit - lower
            // the floor in the SAME commit that removes the control, the way the Settings
            // row below was lowered 15 -> 10.
            //
            // RESTORED 2026-09-11: commit 454b4df7e added the explanatory comment above and
            // DELETED the row itself, so from then until now the mod's entry-point window -
            // and the Timeline row below, deleted the same way - had no budget gate at all.
            // Neither deletion was intended; both rows are back with their stated floors.
            // Floor 7 -> 5 (2026-11-08, W6): the Logistics launcher and the candidate
            // banner's Dismiss moved, unchanged, into the Logistics window's main-window
            // section; the next row budgets them at this same width and height.
            yield return new object[] { "UI/ParsekUI.cs", 250f, 5, TooltipEchoBox.DoubleLine };
            // The Logistics window's section of the MAIN window (LogisticsWindowUI.
            // MainWindowSection.cs): its tooltips echo in the main window's strip, so it is
            // budgeted as the main window. Floor 1: Dismiss. The launcher's hover is chosen by
            // LogisticsButtonState.Tooltip and budgeted in LogisticsButtonStateTests.
            yield return new object[] { "UI/LogisticsWindowUI.MainWindowSection.cs", 250f, 1, TooltipEchoBox.DoubleLine };
            // Settings: DrawIfOpen seeds new Rect(..., 280, 600) on first open. The floor
            // dropped 15 -> 10 with the 2026-08-27 settings simplification (the Recording,
            // Stock UI, auto-backup, landing-body-alignment and force-faithful controls
            // and their tooltips were retired), and 10 -> 9 when the supply route overview
            // line and its toggle went (2026-11-12).
            yield return new object[] { "UI/SettingsWindowUI.cs", 280f, 9, TooltipEchoBox.DoubleLine };
            // Kerbals: DefaultWindowWidth = 760 as of the 2026-09-15 column-table rebuild
            // (it was 410, half of Career's 820, while both tabs were indented outlines).
            // The Roster tab's three fixed columns are 190 + 220 + 130 = 540 px plus 200
            // for the expanding "Last flight" column, which 410 cannot hold; the 130 on the
            // date columns is what the first flight measured a compact date needs
            // ("Y1, D01, 02:29" clipped at 80). Budget at the new width:
            // 2 * (760 - 30) / 7 = 208 chars, up from 2 * 380 / 7 = 108. The raise loosens
            // nothing in practice - every literal in the file is still under the OLD 108 -
            // it only stops the gate budgeting a width the window no longer opens at.
            // Floor 5 unchanged: the file carries 9 literal tooltips (two tab labels, three
            // column headers, the plain-bucket fold, the chain expand, the Flights fold,
            // the row cross-link), so a removal still reds this row.
            yield return new object[] { "UI/KerbalsWindowUI.cs", 760f, 5, TooltipEchoBox.DoubleLine };
            // Timeline: DefaultWindowWidth = 940 since the Funds / Science columns
            // (2026-12-12; it was 820).
            // Single-line strip: longest literal is 93 chars; watch-button tooltips cap
            // at 130 (the body Parsek cannot read, which fits the strip).
            // Margin 0 as of 2026-08-29: the file carries exactly 14 literal tooltips
            // against this floor, after RESOURCE-BUDGET-READOUTS-ARE-DEAD removed the
            // "Resources" section header and its per-line tooltip. ANY removal here reds
            // this row immediately - lower the floor in the same commit.
            // RESTORED 2026-09-11 alongside the main-window row above (same accidental
            // deletion in 454b4df7e).
            // Floor 18: the Career view button and the five category buttons added six
            // tooltips; the Custom preset button keeps its own (the short-lived Time fold
            // button and its tooltip are gone). The Contracts and Strategies category
            // hovers became runtime-composed on 2026-09-27 (the Career-mode slot counts
            // appended to a const base), so the scan no longer sees those two; their
            // worst case is pinned by CareerSlotHovers_FitTheTimelineStrip below.
            // Floor 19 (2026-09-28): the "now" divider label carries NowDividerTooltip. The
            // row hovers are runtime-built; TimelineRowHovers_FitTheTimelineStrip pins them.
            // Floor 18 (2026-10-04): the Archived filter button and its tooltip are gone.
            yield return new object[] { "UI/TimelineWindowUI.cs", 940f, 18, TooltipEchoBox.SingleLine };
            // Recordings: DefaultWindowWidth = 1355, held by this budget: wider columns come out
            // of the expanding Name column, never out of a wider window (2026-09-26).
            // Single-line strip: the window's whole help corpus was trimmed to fit one
            // wrapped line at 1355px = 189 chars (the loop-period header tooltip, formerly
            // 204, is the text that used to need the second line).
            // Floor 30 (2026-12-09): the manual folders went (owner ruling), and with them
            // the Group column's G / S / X buttons, the chain block's G and the New Group
            // button; the folder header's two hovers are consts picked at draw time,
            // budgeted by GuiWordingPItemsTests.P9_RenameHovers_StateTheFolderNameRules.
            // Floor 28 (2026-12-26): the Stash hover went with its button and the two Fly hovers
            // became consts picked at draw time; FlySealHovers_FitTheRecordingsStrip budgets them.
            yield return new object[] { "UI/RecordingsTableUI.cs", 1355f, 28, TooltipEchoBox.SingleLine };
            // Missions is not its own window: MissionsWindowUI.DrawMissionsTabContent draws
            // INSIDE the Recordings window, so its tooltips echo in that window's strip and
            // are budgeted at that window's width and height - including its SINGLE-line
            // height. Floor 0 on purpose - every tooltip it renders today comes from
            // MissionPresentation (a const or a runtime build), so the scan finds none; the
            // row exists to budget the first literal added here.
            yield return new object[] { "UI/MissionsWindowUI.cs", 1355f, 0, TooltipEchoBox.SingleLine };
            // Logistics: first-open default new Rect(..., 1556, 500). Single-line strip:
            // the composed Supply-Run cost tooltip was rewritten constant-length (no
            // embedded funds amounts), the Nx cadence tooltip and the status-cell hold
            // tooltip were trimmed to one line; all pinned by the runtime-builder gates.
            yield return new object[] { "UI/LogisticsWindowUI.cs", 1556f, 20, TooltipEchoBox.SingleLine };
            // Real Spawn Control: first-open default new Rect(..., 750, 200). Single-line
            // strip: one tooltipped control whose fixed text is short; long runtime
            // vessel names overflow into the marquee.
            yield return new object[] { "UI/SpawnControlUI.cs", 750f, 0, TooltipEchoBox.SingleLine };
            // Log (StructureListWindowUI): first-open DefaultWindowWidth = 900. Single-line
            // strip; floor 0 on purpose - its one tooltip is runtime-built (the full piece
            // list of an Event cell the builder shortened), so the scan finds no literal;
            // MissionStructureListBuilder's ShortenList cells pin the cell side.
            yield return new object[] { "UI/StructureListWindowUI.cs", 900f, 0, TooltipEchoBox.SingleLine };
            // Mission Profile (MissionProfileWindowUI): first-open DefaultWindowWidth = 1160.
            // Single-line strip; floor 0 - every row hover is the builder's runtime sentence
            // (the strip's marquee carries the long ones) and the caret hovers are consts
            // picked at runtime; ProfileButtonAndCaretHovers_FitTheirStrips pins those.
            yield return new object[] { "UI/MissionProfileWindowUI.cs", 1160f, 0, TooltipEchoBox.SingleLine };
            // Route Trim (RouteTrimWindowUI): first-open DefaultWindowWidth = 980. Single-line
            // strip; floor 0 - its hovers are RouteTrimPresentation consts and runtime row
            // hovers; RouteTrimHovers_FitTheirStrips pins the consts.
            yield return new object[] { "UI/RouteTrimWindowUI.cs", RouteTrimWindowUI.DefaultWindowWidth, 0, TooltipEchoBox.SingleLine };
            // Space Race (SpaceRaceWindowUI): first-open DefaultWindowWidth = 1000. Two-line strip;
            // floor 0 - its words are SpaceRaceText's; SpaceRaceHovers_FitTheirStrips pins them.
            yield return new object[] { "UI/SpaceRaceWindowUI.cs", SpaceRaceWindowUI.DefaultWindowWidth, 0, TooltipEchoBox.DoubleLine };
            // Test runner (Settings-launched) and the global Ctrl+Shift+T twin: 440.
            yield return new object[] { "UI/TestRunnerUI.cs", 440f, 3, TooltipEchoBox.DoubleLine };
            yield return new object[] { "InGameTests/TestRunnerShortcut.cs", 440f, 2, TooltipEchoBox.DoubleLine };
        }

        internal static int BudgetChars(float windowWidthPx, int stripLines)
        {
            return TooltipEchoBox.BudgetChars(windowWidthPx, stripLines);
        }

        // catches: a hover help text growing past what its own window's strip holds
        // (one or two wrapped lines per the row above), which the strip swallows
        // silently instead of reporting - and a host switching its strip height
        // without re-budgeting its texts.
        [Theory]
        [MemberData(nameof(StripWindows))]
        public void LiteralGuiContentTooltips_FitTheHelpStrip(
            string relPath, float windowWidthPx, int minTooltips, int stripLines)
        {
            int budget = BudgetChars(windowWidthPx, stripLines);
            string src = ReadStripWindowSource(relPath);

            int found = 0;
            foreach (var tip in ExtractLiteralGuiContentTooltips(src))
            {
                found++;
                string tipFile;
                int tipLine;
                LocateStripWindowLine(relPath, tip.Line, out tipFile, out tipLine);
                Assert.False(tip.Text.Contains("\n"),
                    string.Format(
                        "{0} line {1}: tooltip contains a hard newline. The help strip is "
                        + "{2} wrapped line(s) tall - a \\n spends one of them on whatever "
                        + "sits before it and clips the rest. Tooltip: \"{3}\"",
                        tipFile, tipLine, stripLines, tip.Text));
                Assert.True(tip.Text.Length <= budget,
                    string.Format(
                        "{0} line {1}: tooltip is {2} chars but the {3}px-wide window holds "
                        + "about {4} in its {5}-line help strip - the tail would scroll in "
                        + "via the marquee instead of reading at a glance. Shorten it "
                        + "(keep what the control does plus the key consequence). "
                        + "Tooltip: \"{6}\"",
                        tipFile, tipLine, tip.Text.Length, windowWidthPx, budget,
                        stripLines, tip.Text));
            }

            Assert.True(found >= minTooltips,
                string.Format(
                    "{0}: found only {1} literal GUIContent tooltips, expected at least {2}. "
                    + "Either the tooltips moved out of the file or the scanner stopped matching - "
                    + "a vacuous budget gate is worse than none.",
                    relPath, found, minTooltips));
        }

        // catches: the Missions tab's Profile button hover (a MissionPresentation const, so
        // the literal scan cannot see it) outgrowing the single-line Recordings strip it
        // echoes in, and the Profile window's caret hovers outgrowing its own strip.
        [Fact]
        public void ProfileButtonAndCaretHovers_FitTheirStrips()
        {
            string button = MissionPresentation.ProfileButtonTooltip;
            Assert.DoesNotContain("\n", button);
            Assert.True(button.Length <= BudgetChars(1355f, TooltipEchoBox.SingleLine), button);
            int profileBudget = BudgetChars(960f, TooltipEchoBox.SingleLine);
            foreach (string caret in new[] { MissionProfileWindowUI.CaretExpandedTooltip,
                                             MissionProfileWindowUI.CaretCollapsedTooltip })
                Assert.True(caret.Length <= profileBudget, caret);
        }

        // catches: the Space Race window's hovers outgrowing its strip, at the longest its own
        // names, dates and counts make them.
        [Fact]
        public void SpaceRaceHovers_FitTheirStrips()
        {
            Assert.True(SpaceRaceText.LauncherHover.Length <= BudgetChars(250f, TooltipEchoBox.DoubleLine));
            int budget = BudgetChars(SpaceRaceWindowUI.DefaultWindowWidth, TooltipEchoBox.DoubleLine);
            string longName = new string('W', 40);
            var view = new SpaceRaceView { Calendar = GameCalendar.StockKerbin };
            for (int i = 0; i < 4; i++)
                view.Players.Add(new RacePlayerBlock { DisplayName = longName + i, Points = RacePoints.FromWhole(1) });
            var texts = new List<string>
            {
                SpaceRaceText.RankingHover, SpaceRaceText.TimelineHover, SpaceRaceText.MilestonesHover, SpaceRaceText.LaunchesHover,
                SpaceRaceText.RuleHover, SpaceRaceText.DayHeaderHover, SpaceRaceText.WorldHover, SpaceRaceText.SpanHover,
                SpaceRaceText.FlyOnHover, SpaceRaceText.GoBackHover, SpaceRaceText.PointsHover, SpaceRaceText.FlownToHover(new RacePlayerBlock()),
                SpaceRaceText.SiteHover, SpaceRaceText.FrontierHover(new RacePlayerBlock()),
                SpaceRaceText.NameHover(new RacePlayerBlock { DisplayName = longName, SharedAt = new DateTime(2020, 1, 1) },
                    new DateTime(2029, 1, 1)),
            };
            Assert.Equal(budget, SpaceRaceText.HoverMost);
            texts.AddRange(new[]
            {
                SpaceRaceText.StatisticsHover, SpaceRaceText.RecordsHover, SpaceRaceText.RecordsHeldHover, SpaceRaceText.FoldHover, SpaceRaceText.CountsHover,
                SpaceRaceText.FinalScoreHover, SpaceRaceText.CurrentScoreHover,
            });
            // Those of the rows are in SpaceRaceTableTests.EveryHover_FitsTheBottomLine.
            foreach (SpaceRaceTab tab in Enum.GetValues(typeof(SpaceRaceTab)))
                texts.Add(SpaceRaceText.TabSaysHover(tab, view));
            RaceDate late = RaceDate.Of(123456789, view.Calendar);
            LadderMilestone longest = LadderStandard1.Rows.OrderByDescending(r => MilestoneWords.WithWorld(r.Id).Length).First();
            var other = new RaceDateView { Player = 0, When = late };
            foreach (int place in new[] { 1, 4 })
                texts.Add(SpaceRaceText.GainHover(view, new RaceGain { Row = new BoardRow(longest, 4), PlaceTaken = place, Other = other }, true));
            var launch = new RaceLaunchView { Flight = new StandingRecording { LaunchSite = new string('W', 100) }, When = late, ShipName = new string('W', 300) };
            texts.Add(SpaceRaceText.LaunchHover(view, new TimelineItem { Launches = new List<RaceLaunchView> { launch } }, 0));
            launch.ShipName = longName;
            texts.Add(SpaceRaceText.LaunchHover(view, new TimelineItem { Launches = Enumerable.Repeat(launch, 40).ToList() }, 0));
            foreach (ClaimStatus marks in new[] { ClaimStatus.None, ClaimStatus.BadDate, ClaimStatus.Unverified,
                         ClaimStatus.NotCheckedHere, ClaimStatus.CannotWatchHere, ClaimStatus.Unverified | ClaimStatus.CannotWatchHere,
                         ClaimStatus.ToolMarked, ClaimStatus.ToolMarked | ClaimStatus.NotCheckedHere,
                         ClaimStatus.Unverified | ClaimStatus.ToolMarked | ClaimStatus.CannotWatchHere,
                         ClaimStatus.ToolMarked | ClaimStatus.NotCheckedHere | ClaimStatus.CannotWatchHere,
                         ClaimStatus.SeenFirst | ClaimStatus.AfterTheEnd | ClaimStatus.CannotWatchHere,
                         ClaimStatus.SeenFirst | ClaimStatus.ArrivedLate | ClaimStatus.CannotWatchHere, ClaimStatus.ArrivedLate,
                         ClaimStatus.SeenFirst | ClaimStatus.NotCheckedHere | ClaimStatus.CannotWatchHere,
                         ClaimStatus.UncountedParts, ClaimStatus.UncountedParts | ClaimStatus.CannotWatchHere,
                         ClaimStatus.UncountedParts | ClaimStatus.NotCheckedHere, ClaimStatus.AfterSaveMark | ClaimStatus.UncountedParts })
            {
                foreach (string why in new[] { FlightCover.NoFlight, FlightCover.NotCovered, FlightCover.FlightNotListed })
                {
                    foreach (RivalFlightSight sight in Enum.GetValues(typeof(RivalFlightSight)))
                    {
                        var row = new BoardRow(longest, 4) { Share = RacePoints.FromWhole(24) };
                        bool holds = marks == ClaimStatus.None || marks == ClaimStatus.CannotWatchHere;
                        if (holds)
                            row.Holders.AddRange(marks == ClaimStatus.None ? new[] { 0, 1, 2, 3 } : new[] { 0 });
                        var cell = new RaceCellView
                        {
                            Date = new RaceDateView
                            {
                                Player = 0, Row = row, When = late, FlightDay = late, Holds = holds,
                                Entry = new BoardEntry(new StandingMilestone())
                                {
                                    Marks = marks, Unproved = why, SeenFirstOf = 1,
                                    Uncounted = new[] { new StandingMark { MarkKind = "outside", Detail = longName }, new StandingMark { MarkKind = "changed", Detail = longName } },
                                    SaveMark = new StandingMark { MarkKind = "x", UT = 123456789 },
                                    SeenFirst = new BoardEntry(new StandingMilestone { UT = 123456789 }),
                                    Tool = (marks & ClaimStatus.ToolMarked) != 0 || marks == ClaimStatus.None
                                        ? new StandingMark { MarkKind = marks == ClaimStatus.None ? FlightTools.TestTooling : nameof(ToolKind.CheatCurrency) } : (StandingMark?)null,
                                },
                            },
                        };
                        for (int i = 0; i < 12; i++)
                            cell.Others.Add(late);
                        cell.Date.Others = cell.Others;
                        cell.Date.ShipName = longName;
                        texts.Add(SpaceRaceText.CellHover(view, cell, sight));
                        texts.Add(SpaceRaceText.DateHover(view, cell.Date, sight, true));
                    }
                }
            }
            Assert.All(texts, t => Assert.True(t.Length <= budget, t.Length + " > " + budget + ": " + t));
        }

        // catches: the Route Trim window's button and row hovers (RouteTrimPresentation
        // consts and refusal sentences, which the literal scan cannot see) outgrowing its
        // single-line strip, and the Logistics detail block's Trim... hovers outgrowing the
        // Logistics strip.
        [Fact]
        public void RouteTrimHovers_FitTheirStrips()
        {
            int trimBudget = BudgetChars(RouteTrimWindowUI.DefaultWindowWidth, TooltipEchoBox.SingleLine);
            var windowTexts = new List<string>
            {
                RouteTrimPresentation.ApplyTooltip, RouteTrimPresentation.CreatePausedTooltip,
                RouteTrimPresentation.CreateActivateTooltip, RouteTrimPresentation.CancelTooltip,
                RouteTrimPresentation.TailReason, RouteTrimPresentation.DockedReason,
                // A docked row's hover with a 20-character stop name and a two-part duration.
                "Docked at Kerbin Fuel Depot Two for 12m 30s. " + RouteTrimPresentation.DockedHoverRule
                    + " " + RouteTrimPresentation.DockedHoverStillWaits,
                "Docked at Kerbin Fuel Depot Two for 12m 30s. " + RouteTrimPresentation.DockedHoverRule
                    + " " + RouteTrimPresentation.DockedHoverKept,
                "Docked at Kerbin Fuel Depot Two for 12m 30s. " + RouteTrimPresentation.DockedHoverRule
                    + " The route waits 1m 20s here.",
                RouteTrimPresentation.SameAsNowReason,
                RouteTrimPresentation.NoTargetReason, RouteTrimRefusals.UnknownSentence,
            };
            foreach (string token in new[]
            {
                RouteTrimRefusals.NothingTicked, RouteTrimRefusals.Gap,
                RouteTrimRefusals.TailTicked, RouteTrimRefusals.EndsWithoutStop, RouteTrimRefusals.EndsAtMining,
                RouteTrimRefusals.BreaksLink,
            })
                windowTexts.Add(RouteTrimRefusals.Sentence(token));
            foreach (string text in windowTexts)
            {
                Assert.DoesNotContain("\n", text);
                Assert.True(text.Length <= trimBudget, text);
            }

            int logisticsBudget = BudgetChars(1556f, TooltipEchoBox.SingleLine);
            var buttonTexts = new List<string> { RouteTrimPresentation.TrimButtonTooltip };
            foreach (string token in new[]
            {
                RouteTrimRefusals.RouteNotPaused, RouteTrimRefusals.RunInFlight,
                RouteTrimRefusals.RouteDormant, RouteTrimRefusals.SourceMissing, RouteTrimRefusals.RouteMissing,
            })
                buttonTexts.Add(RouteTrimPresentation.TrimButtonDisabledReason(token));
            foreach (string text in buttonTexts)
            {
                Assert.DoesNotContain("\n", text);
                Assert.True(text.Length <= logisticsBudget, text);
            }
        }

        // catches: the looped station dock's cause-specific route hold clauses (owner request
        // 2026-12-12), or the saved-flight holds, outgrowing the Logistics window's single-line
        // strip the Status-cell hover echoes in, with the longest compact date in front.
        [Fact]
        public void EndpointHoldClauses_FitTheLogisticsStrip()
        {
            int budget = BudgetChars(1556f, TooltipEchoBox.SingleLine);
            foreach (string detail in new[]
            {
                "stop-9-endpoint-station-off-orbit:Moved", "stop-9-endpoint-station-off-orbit:Moved:speed",
                "stop-9-endpoint-station-off-orbit:OtherBody", "stop-9-endpoint-station-off-orbit:NotAnOrbit",
                "stop-9-endpoint-station-off-orbit:Gone", "stop-9-endpoint-station-off-orbit:Unknown",
                "origin-endpoint-station-off-orbit:Moved", "origin-endpoint-station-off-orbit:Moved:speed",
                "origin-endpoint-station-off-orbit:OtherBody", "origin-endpoint-station-off-orbit:NotAnOrbit",
                "origin-endpoint-station-off-orbit:Gone", "origin-endpoint-station-off-orbit:Unknown",
                "stop-9-endpoint-chain-ghosted:123456789.5", "origin-endpoint-chain-ghosted:123456789.5",
                "stop-9-endpoint-chain-ghosted", "origin-endpoint-chain-ghosted",
                "stop-9-no-vessel-within-radius", "origin-no-vessel-within-radius",
                "stop-9-pid-miss-no-surface-fallback", "origin-pid-miss-no-surface-fallback",
                "endpoint-destroyed-at-delivery:no-vessel-within-radius",
            })
            {
                string clause = LogisticsHoldPresentation.DescribeHold(
                    RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost, detail, 0.0, null, ut => "Y999, D426, 23:59");
                string tip = LogisticsHoldPresentation.FormatHoldDetailLine(clause, 1.0, ut => "Y999, D426, 23:59");
                Assert.DoesNotContain("\n", tip);
                Assert.True(tip.Length <= budget,
                    string.Format("The endpoint hold hover is {0} chars, over the {1}-char single-line "
                        + "Logistics help-strip budget: \"{2}\"", tip.Length, budget, tip));
            }
        }

        // catches: the sampling-density helper (fed into the Settings window's density
        // buttons through a method call, so the source scan above cannot see it)
        // growing past the Settings strip.
        [Fact]
        public void DensityTooltips_FitTheSettingsStrip()
        {
            int budget = BudgetChars(280f, TooltipEchoBox.DoubleLine);
            foreach (SamplingDensity level in
                new[] { SamplingDensity.Low, SamplingDensity.Medium, SamplingDensity.High })
            {
                string tip = ParsekSettings.DensityTooltip(level);
                Assert.DoesNotContain("\n", tip);
                Assert.True(tip.Length <= budget,
                    string.Format(
                        "ParsekSettings.DensityTooltip({0}) is {1} chars, over the {2}-char "
                        + "Settings help-strip budget. Tooltip: \"{3}\"",
                        level, tip.Length, budget, tip));
            }
        }

        // catches: the Recordings Period cell's clamp hover growing past the SINGLE-line
        // Recordings strip. It is composed at runtime from the typed and flown values in
        // the row's unit, so the literal scan cannot see it; the worst case is a long
        // six-decimal value on both sides in every branch (cap, minimum, invalid).
        [Fact]
        public void LoopPeriodClampTooltips_FitTheRecordingsStrip()
        {
            int budget = BudgetChars(1355f, TooltipEchoBox.SingleLine);
            int cap = GhostPlayback.MaxOverlapGhostsPerRecording;
            var tips = new List<string>();
            foreach (LoopTimeUnit unit in new[] { LoopTimeUnit.Sec, LoopTimeUnit.Min, LoopTimeUnit.Hour })
            {
                tips.Add(RecordingsTableUI.BuildLoopPeriodClampTooltip(
                    123456.123457, 987654.987654, 99999999.0, cap, unit));
                tips.Add(RecordingsTableUI.BuildLoopPeriodClampTooltip(
                    1.234567, LoopTiming.MinCycleDuration, 6.0, cap, unit));
                tips.Add(RecordingsTableUI.BuildLoopPeriodClampTooltip(
                    double.NaN, 987654.987654, 99999999.0, cap, unit));
            }
            foreach (string tip in tips)
            {
                Assert.False(string.IsNullOrEmpty(tip));
                Assert.DoesNotContain("\n", tip);
                Assert.True(tip.Length <= budget,
                    string.Format("the Period clamp hover is {0} chars, over the {1}-char "
                        + "single-line Recordings help-strip budget: \"{2}\"",
                        tip.Length, budget, tip));
            }
        }

        // catches: the Unfinished Flights group hover (design section 6.26 / 2.12 Rule 1)
        // growing past the single-line Recordings strip. It is a const in
        // UnfinishedFlightsGroup.cs handed to the group header at runtime, so the
        // RecordingsTableUI literal scan cannot see it.
        [Fact]
        public void UnfinishedFlightsGroupTooltip_FitsTheRecordingsStrip()
        {
            int budget = BudgetChars(1355f, TooltipEchoBox.SingleLine);
            string tip = UnfinishedFlightsGroup.Tooltip;
            Assert.DoesNotContain("\n", tip);
            Assert.Contains("earned nothing", tip);
            Assert.True(tip.Length <= budget,
                string.Format("UnfinishedFlightsGroup.Tooltip is {0} chars, over the {1}-char "
                    + "single-line Recordings help-strip budget: \"{2}\"",
                    tip.Length, budget, tip));
        }

        // catches: the future-RP Re-Fly refusal growing past the narrower of the two
        // windows whose disabled Fly button shows it as its tooltip (Timeline at 820 px,
        // single line; the Recordings table is wider). It is a runtime reason, not a
        // GUIContent literal, so the source scan above cannot see it.
        [Fact]
        public void FutureRewindPointReason_FitsTheTimelineStrip()
        {
            int budget = BudgetChars(820f, TooltipEchoBox.SingleLine);
            string tip = RewindInvoker.FutureRewindPointReason;
            Assert.DoesNotContain("\n", tip);
            Assert.True(tip.Length <= budget,
                string.Format("RewindInvoker.FutureRewindPointReason is {0} chars, over the {1}-char "
                    + "single-line Timeline help-strip budget: \"{2}\"",
                    tip.Length, budget, tip));
        }

        // catches: the before-the-reinstall refusal (owner ruling 7) growing past the
        // single-line Timeline strip, where the greyed Rewind, Fly and Warp to time buttons
        // show it. A runtime reason, so the source scan above cannot see it.
        [Fact]
        public void BeforeReinstallReason_FitsTheTimelineStrip()
        {
            int budget = BudgetChars(820f, TooltipEchoBox.SingleLine);
            string tip = UninstallGapTakeover.BeforeReinstallReason;
            Assert.DoesNotContain("\n", tip);
            Assert.True(tip.Length <= budget,
                string.Format("UninstallGapTakeover.BeforeReinstallReason is {0} chars, over the {1}-char "
                    + "single-line Timeline help-strip budget: \"{2}\"",
                    tip.Length, budget, tip));
        }

        [Fact]
        public void FlySealHovers_FitTheRecordingsStrip()
        {
            int budget = BudgetChars(RecordingsTableUI.DefaultWindowWidth, TooltipEchoBox.SingleLine);
            foreach (string tip in new[]
            {
                RecordingsTableUI.FlyUnfinishedFlightTooltip, RecordingsTableUI.FlySafeEndingTooltip,
                RecordingsTableUI.SealFlightTooltip
            })
            {
                Assert.DoesNotContain("\n", tip);
                Assert.True(tip.Length <= budget, tip);
            }
        }

        // catches: the Timeline's Contracts / Strategies category hover growing past the
        // SINGLE-line Timeline strip once the Career-mode slot counts are appended. The
        // hover is composed at runtime from a const base plus
        // CareerSlotSummary.FormatSlotSentence, so the literal scan cannot see it; the
        // worst case is two-digit counts with a reservation.
        [Fact]
        public void CareerSlotHovers_FitTheTimelineStrip()
        {
            int budget = BudgetChars(TimelineWindowUI.DefaultWindowWidth, TooltipEchoBox.SingleLine);
            var worst = new CareerSlotSummary.SlotUsage
            {
                Active = 12, Limit = 99, Reserved = 44, Free = 43, PeakNeed = 56
            };
            var unlimited = new CareerSlotSummary.SlotUsage { Active = 99, Limit = 999, Unlimited = true };
            foreach (CareerSlotSummary.SlotUsage usage in new[] { worst, unlimited })
            {
                string contracts = TimelineWindowUI.BuildCategoryTooltip(
                    TimelineWindowUI.ContractsToggleTooltip,
                    CareerSlotSummary.FormatSlotSentence(CareerSlotSummary.SlotKind.Contracts, usage));
                string strategies = TimelineWindowUI.BuildCategoryTooltip(
                    TimelineWindowUI.StrategiesToggleTooltip,
                    CareerSlotSummary.FormatSlotSentence(CareerSlotSummary.SlotKind.Strategies, usage));
                foreach (string tip in new[] { contracts, strategies })
                {
                    Assert.DoesNotContain("\n", tip);
                    Assert.True(tip.Length <= budget,
                        string.Format("the Timeline category hover is {0} chars, over the {1}-char "
                            + "single-line Timeline help-strip budget: \"{2}\"",
                            tip.Length, budget, tip));
                }
            }
        }

        // catches: a Timeline row hover growing past the SINGLE-line Timeline strip. The row
        // hovers are composed at runtime (ReservationExplanation.ForTimelineRow and the
        // TimelineRowHover builders), so the literal scan cannot see them; each builder's
        // worst realistic case is pinned here: a four-digit year and three-digit day, the
        // longest held control, six-digit rewards, three crew plus "+N", a long biome. A
        // hover that stacks several of these (a future contract accept: hold + terms) is
        // the one composition allowed to run into the marquee; each part reads alone.
        [Fact]
        public void TimelineRowHovers_FitTheTimelineStrip()
        {
            int budget = BudgetChars(TimelineWindowUI.DefaultWindowWidth, TooltipEchoBox.SingleLine);
            System.Func<double, string> worstDate = ut => "Y1234, D426, 23:59";
            var tips = new List<string>();

            foreach (GameActionNotCountedReason r in System.Enum.GetValues(typeof(GameActionNotCountedReason)))
                if (r != GameActionNotCountedReason.None)
                    tips.Add(TimelineRowHover.NotCounted(r));

            var rows = new[]
            {
                new GameAction { UT = 600, Type = GameActionType.StrategyActivate, StrategyId = "s" },
                new GameAction { UT = 600, Type = GameActionType.ContractAccept, ContractId = "c" },
                new GameAction { UT = 600, Type = GameActionType.KerbalHire, KerbalName = "k" },
                // A facility level change holds Upgrade and Rebuild (the longest held-control name).
                new GameAction { UT = 600, Type = GameActionType.FacilityUpgrade, FacilityId = "f", ToLevel = 1,
                    FacilityDowngrade = true },
            };
            var index = CommittedFutureIndex.Build(rows, id => true, id => null, null);
            foreach (var a in rows)
                tips.Add(ReservationExplanation.ForTimelineRow(
                    new TimelineEntry { UT = a.UT, Action = a }, index, 0, worstDate));

            tips.Add(TimelineRowHover.ContractAccept(
                new GameAction { DeadlineUT = 900, AdvanceFunds = 123456f },
                new GameAction { FundsReward = 987654f, RepReward = 150f },
                "C7 Aerospace Division", worstDate));
            tips.Add(TimelineRowHover.ContractOutcome(
                new GameAction { Type = GameActionType.ContractComplete, RepReward = 150f, ScienceReward = 99.5f },
                "Kerbal X Mun Lander"));
            tips.Add(TimelineRowHover.ContractOutcome(
                new GameAction { Type = GameActionType.ContractFail, FundsPenalty = 123456f, RepPenalty = 150f },
                "Kerbal X Mun Lander"));
            tips.Add(TimelineRowHover.Launch(
                new[] { "Valentina Kerman", "Jebediah Kerman", "Bartbro Kerman", "Bill Kerman" },
                TimelineRowHover.LaunchEnd(new Recording
                {
                    TerminalStateValue = TerminalState.Splashed,
                    TerminalPosition = new SurfacePosition { body = "Kerbin" },
                    EndBiome = "Northern Ice Shelf"
                }),
                "Mun Landing 2"));
            tips.Add(TimelineRowHover.RecordPartlyCounted(new GameAction
            {
                Type = GameActionType.MilestoneAchievement, MilestoneId = "RecordsAltitude",
                RecordPartlyCredited = true, RecordThresholdsTotal = 99, RecordThresholdsCredited = 1
            }));
            tips.Add(TimelineRowHover.ToppedUpText);
            tips.Add(TimelineWindowUI.NowDividerTooltip);

            foreach (string tip in tips)
            {
                Assert.False(string.IsNullOrEmpty(tip));
                Assert.DoesNotContain("\n", tip);
                Assert.True(tip.Length <= budget,
                    string.Format("a Timeline row hover is {0} chars, over the {1}-char single-line "
                        + "Timeline help-strip budget: \"{2}\"", tip.Length, budget, tip));
            }
        }

        // The time between two runs at its longest: years and days on both numbers.
        private static string LongRunGap()
        {
            const double year = 426.0 * 6.0 * 3600.0;
            return LogisticsRoutePresentation.FormatRunGap(50.0 * year - 1.0, 100.0 * year - 1.0, true);
        }

        // catches: any of the Logistics window's runtime-composed tooltips growing past
        // its SINGLE-line strip (the source scan cannot see these - they are builders,
        // not literals). The Nx cadence tooltip is the longest composed text in the
        // window; the status-cell hold tooltip must stay one hard-newline-free line.
        [Fact]
        public void RuntimeComposedLogisticsTooltips_FitTheSingleLineStrip()
        {
            int budget = BudgetChars(1556f, TooltipEchoBox.SingleLine);

            string flatNx = LogisticsIntervalPresentation.BuildNxCellTooltip(
                windowedBasis: false, multiplier: 4, basisLabel: null, formattedTransit: "99y 425d 5h 59m 59s");
            string windowedNx = LogisticsIntervalPresentation.BuildNxCellTooltip(
                windowedBasis: true, multiplier: 3, basisLabel: "Kerbin-Mun synodic", formattedTransit: "12.5d",
                runGap: LongRunGap());
            Assert.Contains(LongRunGap(), windowedNx);
            Assert.DoesNotContain("\n", flatNx);
            Assert.DoesNotContain("\n", windowedNx);
            Assert.True(flatNx.Length <= budget,
                string.Format("BuildNxCellTooltip(flat) is {0} chars, over the {1}-char "
                    + "single-line Logistics help-strip budget: \"{2}\"",
                    flatNx.Length, budget, flatNx));
            Assert.True(windowedNx.Length <= budget,
                string.Format("BuildNxCellTooltip(windowed) is {0} chars, over the {1}-char "
                    + "single-line Logistics help-strip budget: \"{2}\"",
                    windowedNx.Length, budget, windowedNx));

            // Status-cell hold hover: the dated detail line, fed REAL DescribeHold
            // productions - a hand-typed clause can drift from what the builder actually
            // emits (it once omitted a raw token DescribeHold used to append in parentheses).
            // The unresolved-pickup-source family is the longest FIXED wording and must
            // fit the one-line budget outright, with the longest KSP compact date
            // ("Y999, D426, 23:59") in front of it.
            string unresolvedClause = LogisticsHoldPresentation.DescribeHold(
                RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo,
                "pickup-source-unresolved:origin", 0.0);
            Assert.Contains("could not be found", unresolvedClause);
            string statusTip = LogisticsHoldPresentation.FormatHoldDetailLine(
                unresolvedClause, 1.0, ut => "Y999, D426, 23:59");
            Assert.DoesNotContain("\n", statusTip);
            Assert.True(statusTip.Length <= budget,
                string.Format("The dated hold hover with the unresolved-source clause is {0} "
                    + "chars, over the {1}-char single-line Logistics help-strip budget: \"{2}\"",
                    statusTip.Length, budget, statusTip));

            // Hold clauses that interpolate USER-CHOSEN names (source vessel,
            // reserving route) are unbounded - no fixed budget can pin them, and the
            // strip's overflow marquee is the recovery path for that long tail. What
            // MUST hold for them is newline-freedom: a \n pushes the clause onto a
            // clipped line no horizontal scroll can ever reveal.
            string reservedClause = LogisticsHoldPresentation.DescribeHold(
                RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo,
                "origin-lacks-source-reserved:12345:Minmus Flats Refinery Complex Alpha"
                + ":Ore:Duna Transfer Window Resupply Run 3",
                0.0);
            Assert.Contains("Minmus Flats Refinery Complex Alpha", reservedClause);
            string reservedTip = LogisticsHoldPresentation.FormatHoldDetailLine(
                reservedClause, 1.0, ut => "Y1, D06, 14:05");
            Assert.DoesNotContain("\n", reservedTip);

            // GUI-P20 multi-stop Destination tooltip: a list composed per stop, so its
            // length grows with the route. Worst case: every stop in the coords
            // fallback (an EndpointLost route resolves no names) with the longest
            // role, eight stops - it must cap itself to the strip with "... +N more".
            Assert.Equal(1556f, LogisticsWindowUI.DefaultWindowWidth);
            var coordTexts = new List<string>();
            var longRoles = new List<string>();
            for (int i = 0; i < 8; i++)
            {
                coordTexts.Add(LogisticsDeliveryPresentation.FormatEndpointCoords(new RouteEndpoint
                {
                    BodyName = "Kerbin",
                    IsSurface = true,
                    Latitude = -89.99 + i,
                    Longitude = -179.99 + i,
                }));
                longRoles.Add("pickup + delivery");
            }
            string stopList = LogisticsDeliveryPresentation.FormatStopListTooltip(
                coordTexts, longRoles,
                TooltipEchoBox.BudgetChars(LogisticsWindowUI.DefaultWindowWidth, TooltipEchoBox.SingleLine));
            Assert.DoesNotContain("\n", stopList);
            Assert.Contains("more", stopList);
            Assert.True(stopList.Length <= budget,
                string.Format("FormatStopListTooltip(8 coords stops) is {0} chars, over the {1}-char "
                    + "single-line Logistics help-strip budget: \"{2}\"",
                    stopList.Length, budget, stopList));
        }

        // catches: a Logistics Model 1 hover (the merged Status sentence, the dated Next
        // hover, the Every hover, the sort-header hovers) growing past the single-line
        // strip or gaining a hard newline. All are composed at runtime or handed to the
        // shared sortable header, so the literal scanner cannot see them. The dates use
        // the longest KSP compact form.
        [Fact]
        public void LogisticsRouteHovers_FitTheSingleLineStrip()
        {
            int budget = BudgetChars(1556f, TooltipEchoBox.SingleLine);
            System.Func<double, string> date = ut => "Y999, D426, 23:59";
            var texts = new List<string>
            {
                LogisticsRoutePresentation.RouteHeaderTooltip,
                LogisticsRoutePresentation.EveryHeaderTooltip,
                LogisticsRoutePresentation.NextHeaderTooltip,
                LogisticsRoutePresentation.StatusHeaderTooltip,
                LogisticsRoutePresentation.RunsTooltip,
                LogisticsRoutePresentation.CancelButtonTooltip,
                // The detail block's Update parts hover with its longest date, and its greyed
                // reason (both runtime-picked, so the literal scan cannot see them).
                LogisticsRoutePresentation.FormatUpdatePartsTooltip(100.0, date),
                LogisticsRoutePresentation.UpdatePartsInFlightReason,
                // The detail block's Warp to next... hovers and greyed reasons.
                LogisticsRoutePresentation.RouteWarpTooltip + LogisticsRoutePresentation.RouteWarpHeldNote,
                LogisticsRoutePresentation.RouteWarpStopTooltip,
                LogisticsRoutePresentation.RouteWarpPausedReason,
                LogisticsRoutePresentation.RouteWarpBrokenReason,
                LogisticsRoutePresentation.RouteWarpLastRunReason,
                LogisticsRoutePresentation.RouteWarpUnknownReason,
                LogisticsRoutePresentation.RouteWarpTooCloseReason,
                "Sending one run. " + LogisticsRoutePresentation.FormatDeliveringTooltip(1.0, 2.0, date),
                LogisticsRoutePresentation.EveryTooltip(true, "(launch window schedule)"),
                LogisticsRoutePresentation.EveryTooltip(true, "(launch window schedule)", LongRunGap()),
                LogisticsRoutePresentation.FormatNextTooltip(
                    LogisticsCountdownPresentation.CountdownBranch.RechecksIn, 100.0, true, true, date),
                LogisticsRoutePresentation.FormatNextTooltip(
                    LogisticsCountdownPresentation.CountdownBranch.None, 100.0, false, false, date),
            };
            foreach (RouteStatus status in (RouteStatus[])System.Enum.GetValues(typeof(RouteStatus)))
            foreach (bool sending in new[] { false, true })
            foreach (bool lost in new[] { false, true })
            {
                var cell = LogisticsRoutePresentation.ClassifyStatus(status, sending, false, null, 0, lost);
                texts.Add(LogisticsRoutePresentation.StatusTooltip(
                    cell, status, null, 0, 100.0, 200.0, lost, date));
                texts.Add(LogisticsRoutePresentation.StatusTooltip(
                    cell, status, null, 0, 100.0, 200.0, lost, date, rescanOffered: false));
            }
            foreach (string t in texts)
            {
                Assert.DoesNotContain("\n", t);
                Assert.True(t.Length <= budget, string.Format(
                    "Logistics hover is {0} chars, over the {1}-char single-line strip budget: \"{2}\"",
                    t.Length, budget, t));
            }
        }

        // catches: a Recordings sort-header tooltip growing past that window's SINGLE-line
        // strip, or gaining a hard newline. These texts never reach a
        // `new GUIContent(label, tooltip)` in the file - they are passed as the trailing
        // plain-string argument of DrawSortableHeader(...) and handed to a GUIContent built
        // in ParsekUI - so the literal scanner above cannot see them and they shipped
        // unbudgeted and un-newline-checked.
        [Fact]
        public void SortableHeaderTooltips_FitTheRecordingsStrip()
        {
            const string RelPath = "UI/RecordingsTableUI.cs";
            int budget = BudgetChars(1355f, TooltipEchoBox.SingleLine);
            // Comments blanked (length-preserving, literals untouched, so both the decoded
            // tooltip text and the reported line numbers stay exact): a commented-out
            // DrawSortableHeader call must not count toward the anti-vacuity floor below.
            string src = SourceScanText.StripCSharpComments(ReadStripWindowSource(RelPath));

            const string Needle = "DrawSortableHeader(";
            int found = 0;
            int i = 0;
            while (true)
            {
                int start = src.IndexOf(Needle, i, StringComparison.Ordinal);
                if (start < 0)
                    break;
                int open = start + Needle.Length;
                int end = FindMatchingParen(src, open);
                if (end < 0)
                    break;
                i = end + 1;

                List<string> args = SplitTopLevelArgs(src.Substring(open, end - open));
                if (args.Count == 0)
                    continue;
                // The tooltip is the LAST parameter. The method's own declaration
                // ("string tooltip = null") and any call passing a non-literal fail to
                // decode as a literal run and are skipped, same as the GUIContent scan.
                string tip;
                if (!TryDecodeLiteralRun(args[args.Count - 1], out tip))
                    continue;

                found++;
                string lineFile;
                int line;
                LocateStripWindowLine(RelPath, CountLines(src, start), out lineFile, out line);
                Assert.False(tip.Contains("\n"),
                    string.Format(
                        "{0} line {1}: sort-header tooltip contains a hard newline. The "
                        + "Recordings help strip is one wrapped line tall and its overflow "
                        + "marquee scrolls horizontally only - the tail after a \\n can never "
                        + "be read. Tooltip: \"{2}\"",
                        lineFile, line, tip));
                Assert.True(tip.Length <= budget,
                    string.Format(
                        "{0} line {1}: sort-header tooltip is {2} chars but the 1355px-wide "
                        + "Recordings window holds about {3} in its single-line help strip - "
                        + "the tail would scroll in via the marquee instead of reading at a "
                        + "glance. Tooltip: \"{4}\"",
                        lineFile, line, tip.Length, budget, tip));
            }

            Assert.True(found >= 6,
                string.Format(
                    "{0}: found only {1} literal DrawSortableHeader tooltips, expected at "
                    + "least 6 (#-less sortable columns: Name, Phase, Site, Launch, Duration, "
                    + "Status). Either they moved or the parser stopped matching - a vacuous "
                    + "budget gate is worse than none.",
                    RelPath, found));
        }

        // catches: a window switching its TooltipEchoBox construction to a different
        // strip height without updating its StripWindows row - the dangerous
        // direction (constructor goes SingleLine, row stays DoubleLine) would keep
        // budgeting that window's texts at TWICE the real strip capacity with the
        // suite green, which is exactly the drift this gate exists to prevent.
        [Theory]
        [MemberData(nameof(StripWindows))]
        public void StripHeightColumn_MatchesTheWindowConstructor(
            string relPath, float windowWidthPx, int minTooltips, int stripLines)
        {
            string src = ReadStripWindowSource(relPath);
            List<int> constructed = ExtractTooltipEchoBoxLineArgs(src);

            if (relPath == "UI/MissionsWindowUI.cs")
            {
                // Hosted content: draws inside the Recordings window and owns no
                // TooltipEchoBox of its own. If one ever appears here, this row's
                // hand-me-down height stops being derived from the host - re-point
                // the row at the strip the file actually constructs.
                Assert.True(constructed.Count == 0,
                    relPath + " now constructs its own TooltipEchoBox - update its "
                    + "StripWindows row to that strip's height instead of the host's.");
                return;
            }

            if (relPath == "UI/LogisticsWindowUI.MainWindowSection.cs")
            {
                // Hosted content too: the Logistics window's section of the MAIN window
                // owns no strip, and its tooltips echo in the main window's. Cross-check the
                // row against the strip the host (ParsekUI.cs) constructs.
                Assert.True(constructed.Count == 0,
                    relPath + " now constructs its own TooltipEchoBox - update its "
                    + "StripWindows row to that strip's height instead of the host's.");
                List<int> host = ExtractTooltipEchoBoxLineArgs(ReadStripWindowSource("UI/ParsekUI.cs"));
                Assert.True(host.Count == 1 && host[0] == stripLines,
                    relPath + ": the row budgets " + stripLines + " line(s) but its host, the "
                    + "main window, constructs " + string.Join(",", host) + ".");
                return;
            }

            Assert.True(constructed.Count == 1,
                string.Format(
                    "{0} ({1}px, floor {2}): expected exactly one 'new TooltipEchoBox(' "
                    + "construction, found {3} - the strip-height column cannot be "
                    + "cross-checked.",
                    relPath, windowWidthPx, minTooltips, constructed.Count));
            Assert.True(stripLines == constructed[0],
                string.Format(
                    "{0}: the StripWindows row budgets {1} line(s) but the window constructs "
                    + "a {2}-line strip - re-budget the row (and its texts) to match.",
                    relPath, stripLines, constructed[0]));
        }

        // catches: the Kerbals row budgeting a width the window no longer opens at. The
        // strip-height column is already cross-checked against the window constructor
        // above; this does the same for the WIDTH column of the one row whose window
        // exposes its first-open width as a constant. The dangerous direction is a window
        // widening while the row stays narrow, which keeps the suite green while the gate
        // budgets less than the strip really holds - the reverse of a useful gate.
        [Fact]
        public void TheKerbalsRowWidthIsTheWindowsOwnFirstOpenWidth()
        {
            float rowWidth = float.NaN;
            foreach (object[] row in StripWindows())
            {
                if ((string)row[0] != "UI/KerbalsWindowUI.cs") continue;
                rowWidth = (float)row[1];
            }
            Assert.False(float.IsNaN(rowWidth),
                "the Kerbals row is gone from StripWindows - restore it or delete this cell");
            Assert.Equal(KerbalsWindowUI.DefaultWindowWidth, rowWidth);
        }

        // ------------------------------------------------------------------
        // Scanner
        // ------------------------------------------------------------------

        internal struct LiteralTooltip
        {
            public int Line;
            public string Text;
        }

        /// <summary>
        /// Yields the decoded second argument of every <c>new GUIContent(a, b)</c> whose
        /// second argument is a plain string literal or a <c>+</c> concatenation of them.
        /// Calls whose tooltip is a variable, a method call or an interpolation are
        /// skipped - a source scan cannot know their runtime length.
        /// </summary>
        internal static List<LiteralTooltip> ExtractLiteralGuiContentTooltips(string src)
        {
            // Comments blanked first. StripCSharpComments is length-preserving and leaves string
            // literals whole, so the decoded tooltips and the line numbers reported below are
            // unchanged - but a commented-out `new GUIContent(label, tooltip)` no longer counts
            // toward the caller's anti-vacuity floor, which on the margin-0 rows was the
            // fail-GREEN direction the floor exists to prevent.
            src = SourceScanText.StripCSharpComments(src);
            var result = new List<LiteralTooltip>();
            const string Needle = "new GUIContent(";
            int i = 0;
            while (true)
            {
                int start = src.IndexOf(Needle, i, StringComparison.Ordinal);
                if (start < 0)
                    break;
                int open = start + Needle.Length;
                int end = FindMatchingParen(src, open);
                if (end < 0)
                    break;
                i = end + 1;

                List<string> args = SplitTopLevelArgs(src.Substring(open, end - open));
                if (args.Count < 2)
                    continue;
                string text;
                if (!TryDecodeLiteralRun(args[1], out text)
                    && !TryResolveSameFileConst(src, args[1], out text))
                    continue;

                result.Add(new LiteralTooltip
                {
                    Line = CountLines(src, start),
                    Text = text
                });
            }
            return result;
        }

        /// <summary>Index of the ')' closing the '(' that precedes <paramref name="from"/>.</summary>
        private static int FindMatchingParen(string src, int from)
        {
            int depth = 1;
            bool inString = false;
            bool verbatim = false;
            bool escaped = false;
            for (int k = from; k < src.Length; k++)
            {
                char c = src[k];
                if (inString)
                {
                    if (verbatim)
                    {
                        if (c == '"')
                        {
                            if (k + 1 < src.Length && src[k + 1] == '"') { k++; continue; }
                            inString = false;
                            verbatim = false;
                        }
                    }
                    else if (escaped) { escaped = false; }
                    else if (c == '\\') { escaped = true; }
                    else if (c == '"') { inString = false; }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    escaped = false;
                    verbatim = k > from && src[k - 1] == '@';
                }
                else if (c == '(') depth++;
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0)
                        return k;
                }
            }
            return -1;
        }

        private static List<string> SplitTopLevelArgs(string inner)
        {
            var args = new List<string>();
            var cur = new StringBuilder();
            int depth = 0;
            bool inString = false;
            bool verbatim = false;
            bool escaped = false;
            for (int k = 0; k < inner.Length; k++)
            {
                char c = inner[k];
                if (inString)
                {
                    cur.Append(c);
                    if (verbatim)
                    {
                        if (c == '"')
                        {
                            if (k + 1 < inner.Length && inner[k + 1] == '"')
                            {
                                cur.Append(inner[k + 1]);
                                k++;
                                continue;
                            }
                            inString = false;
                            verbatim = false;
                        }
                    }
                    else if (escaped) { escaped = false; }
                    else if (c == '\\') { escaped = true; }
                    else if (c == '"') { inString = false; }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    escaped = false;
                    verbatim = k > 0 && inner[k - 1] == '@';
                    cur.Append(c);
                }
                else if (c == '(' || c == '[' || c == '{') { depth++; cur.Append(c); }
                else if (c == ')' || c == ']' || c == '}') { depth--; cur.Append(c); }
                else if (c == ',' && depth == 0)
                {
                    args.Add(cur.ToString());
                    cur.Length = 0;
                }
                else cur.Append(c);
            }
            if (cur.ToString().Trim().Length > 0)
                args.Add(cur.ToString());
            return args;
        }

        /// <summary>
        /// True when <paramref name="arg"/> is nothing but string literals joined by '+',
        /// in which case <paramref name="text"/> receives the decoded concatenation.
        /// </summary>
        private static bool TryDecodeLiteralRun(string arg, out string text)
        {
            text = null;
            string a = StripLineComments(arg).Trim();
            var sb = new StringBuilder();
            int k = 0;
            bool any = false;
            while (k < a.Length)
            {
                // Only whitespace or a single '+' may sit between literals.
                while (k < a.Length && char.IsWhiteSpace(a[k])) k++;
                if (any)
                {
                    if (k >= a.Length) break;
                    if (a[k] != '+') return false;
                    k++;
                    while (k < a.Length && char.IsWhiteSpace(a[k])) k++;
                }
                if (k >= a.Length) break;
                if (a[k] != '"') return false;
                k++;
                while (k < a.Length && a[k] != '"')
                {
                    if (a[k] == '\\' && k + 1 < a.Length)
                    {
                        char esc = a[k + 1];
                        if (esc == 'n') sb.Append('\n');
                        else if (esc == 't') sb.Append('\t');
                        else if (esc == 'r') sb.Append('\r');
                        else if (esc == 'u' && k + 5 < a.Length)
                        {
                            sb.Append((char)Convert.ToInt32(a.Substring(k + 2, 4), 16));
                            k += 4;
                        }
                        else sb.Append(esc);
                        k += 2;
                        continue;
                    }
                    sb.Append(a[k]);
                    k++;
                }
                if (k >= a.Length) return false;
                k++; // closing quote
                any = true;
            }
            if (!any) return false;
            text = sb.ToString();
            return true;
        }

        /// <summary>
        /// Resolves <paramref name="arg"/> when it is a bare identifier naming a
        /// <c>const string</c> declared in the same file whose initializer is a plain
        /// literal run. Method calls, member accesses and cross-file consts still
        /// cannot be scanned.
        /// </summary>
        private static bool TryResolveSameFileConst(string src, string arg, out string text)
        {
            text = null;
            string id = StripLineComments(arg).Trim();
            if (id.Length == 0 || (!char.IsLetter(id[0]) && id[0] != '_'))
                return false;
            foreach (char c in id)
            {
                if (!char.IsLetterOrDigit(c) && c != '_')
                    return false;
            }

            string decl = "const string " + id;
            int at = 0;
            while (true)
            {
                at = src.IndexOf(decl, at, StringComparison.Ordinal);
                if (at < 0)
                    return false;
                int after = at + decl.Length;
                // Reject a longer identifier that merely starts with ours.
                if (after < src.Length
                    && (char.IsLetterOrDigit(src[after]) || src[after] == '_'))
                {
                    at = after;
                    continue;
                }
                int eq = src.IndexOf('=', after);
                if (eq < 0)
                    return false;
                int semi = FindStatementEnd(src, eq + 1);
                if (semi < 0)
                    return false;
                return TryDecodeLiteralRun(src.Substring(eq + 1, semi - eq - 1), out text);
            }
        }

        /// <summary>Index of the ';' ending the initializer at <paramref name="from"/>, string-aware.</summary>
        private static int FindStatementEnd(string src, int from)
        {
            bool inString = false, verbatim = false, escaped = false;
            for (int k = from; k < src.Length; k++)
            {
                char c = src[k];
                if (inString)
                {
                    if (verbatim)
                    {
                        if (c == '"')
                        {
                            if (k + 1 < src.Length && src[k + 1] == '"') { k++; continue; }
                            inString = false;
                            verbatim = false;
                        }
                    }
                    else if (escaped) { escaped = false; }
                    else if (c == '\\') { escaped = true; }
                    else if (c == '"') { inString = false; }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    escaped = false;
                    verbatim = k > from && src[k - 1] == '@';
                }
                else if (c == ';')
                    return k;
            }
            return -1;
        }

        /// <summary>
        /// The strip height of every <c>new TooltipEchoBox(...)</c> in
        /// <paramref name="src"/>: the (spacing, lines) overload's second argument read
        /// by its SingleLine/DoubleLine token; the zero- and one-argument overloads
        /// default to <see cref="TooltipEchoBox.DoubleLine"/>; anything unclassifiable
        /// yields -1 so the cross-check fails loudly instead of guessing.
        /// </summary>
        internal static List<int> ExtractTooltipEchoBoxLineArgs(string src)
        {
            var result = new List<int>();
            string code = SourceScanText.StripCSharpComments(src);
            const string Needle = "new TooltipEchoBox(";
            int i = 0;
            while (true)
            {
                int start = code.IndexOf(Needle, i, StringComparison.Ordinal);
                if (start < 0)
                    break;
                int open = start + Needle.Length;
                int end = FindMatchingParen(code, open);
                if (end < 0)
                    break;
                i = end + 1;
                List<string> args = SplitTopLevelArgs(code.Substring(open, end - open));
                if (args.Count < 2)
                {
                    result.Add(TooltipEchoBox.DoubleLine);
                    continue;
                }
                string lineArg = args[1].Trim();
                if (lineArg.EndsWith("SingleLine", StringComparison.Ordinal))
                    result.Add(TooltipEchoBox.SingleLine);
                else if (lineArg.EndsWith("DoubleLine", StringComparison.Ordinal))
                    result.Add(TooltipEchoBox.DoubleLine);
                else
                    result.Add(-1);
            }
            return result;
        }

        private static string StripLineComments(string s)
        {
            var sb = new StringBuilder();
            bool inString = false;
            bool escaped = false;
            for (int k = 0; k < s.Length; k++)
            {
                char c = s[k];
                if (inString)
                {
                    sb.Append(c);
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '/' && k + 1 < s.Length && s[k + 1] == '/')
                {
                    while (k < s.Length && s[k] != '\n') k++;
                    sb.Append('\n');
                    continue;
                }
                if (c == '"') { inString = true; escaped = false; }
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static int CountLines(string src, int offset)
        {
            int line = 1;
            for (int k = 0; k < offset && k < src.Length; k++)
                if (src[k] == '\n') line++;
            return line;
        }

        /// <summary>Reads a file under <c>Source/Parsek/</c>. Internal because a source
        /// gate in another class reuses it rather than carrying a second copy of the
        /// five-segment walk to the repo root.</summary>
        internal static string ReadParsekSource(string relPath)
        {
            return File.ReadAllText(ParsekSourcePath(relPath));
        }

        private static string ParsekSourcePath(string relPath)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = Path.Combine(
                root, "Source", "Parsek", relPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                path = Path.Combine(root, "Parsek", relPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "Source file not found at " + path);
            return path;
        }

        // RecordingsTableUI, MissionsWindowUI and LogisticsWindowUI are each one partial
        // class split over <Class>.cs and its <Class>.<Area>.cs files. Their rows read the
        // whole class as one text (<Class>SourceFiles.ReadAll), so the scans count exactly
        // what the single file held and a const declared in the main file still resolves for
        // a GUIContent in an area file. Every other row reads its one file.
        private const string RecordingsTableRelPath = "UI/RecordingsTableUI.cs";
        private const string MissionsWindowRelPath = "UI/MissionsWindowUI.cs";
        private const string LogisticsWindowRelPath = "UI/LogisticsWindowUI.cs";

        /// <summary>The files of a split class's row, in read order; null for a one-file row.</summary>
        private static IReadOnlyList<string> SplitClassPaths(string relPath)
        {
            string dir = Path.GetDirectoryName(ParsekSourcePath(relPath));
            if (relPath == RecordingsTableRelPath)
                return RecordingsTableUISourceFiles.Paths(dir);
            if (relPath == MissionsWindowRelPath)
                return MissionsWindowUISourceFiles.Paths(dir);
            if (relPath == LogisticsWindowRelPath)
                return LogisticsWindowUISourceFiles.Paths(dir);
            return null;
        }

        private static string ReadStripWindowSource(string relPath)
        {
            IReadOnlyList<string> paths = SplitClassPaths(relPath);
            if (paths == null)
                return ReadParsekSource(relPath);
            var texts = new List<string>();
            foreach (string path in paths)
                texts.Add(SourceTextCache.ReadAllText(path));
            return string.Join("\n", texts);
        }

        /// <summary>Maps a 1-based line of <see cref="ReadStripWindowSource"/>'s text back
        /// to the file and line it came from, for the failure messages.</summary>
        private static void LocateStripWindowLine(string relPath, int line, out string file, out int fileLine)
        {
            file = relPath;
            fileLine = line;
            IReadOnlyList<string> paths = SplitClassPaths(relPath);
            if (paths == null)
                return;
            int start = 1;
            foreach (string path in paths)
            {
                int lines = SourceTextCache.ReadAllText(path).Split('\n').Length;
                if (line < start + lines)
                {
                    file = "UI/" + Path.GetFileName(path);
                    fileLine = line - start + 1;
                    return;
                }
                start += lines;
            }
        }
    }
}
