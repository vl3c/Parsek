using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner request 2026-12-09 (docs/parsek-timeline-design.md 4.1 / 4.2 / 4.4): EVA and
    /// Board rows show in Details only, and cheat changes of funds, science and reputation
    /// show as one pink Overview row per run ("Cheat: +100000 funds +100 sci +10 rep").
    /// </summary>
    [Collection("Sequential")]
    public class TimelineCheatAndEvaRowsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private static readonly string Cheating = LiveOnlyIncome.CheatReason;

        public TimelineCheatAndEvaRowsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            ParsekTimeFormat.ResetForTesting();
        }

        private static int seq;

        private static GameAction Cheat(StockPool pool, double delta, double ut)
        {
            GameAction row = LiveOnlyIncome.BuildCheatChangeRow(pool, delta, ut);
            row.ActionId = "cheat-" + (++seq).ToString(System.Globalization.CultureInfo.InvariantCulture);
            row.CaptureSequence = seq;
            return row;
        }

        private static List<TimelineEntry> Build(params GameAction[] actions)
        {
            return TimelineBuilder.Build(new List<Recording>(), actions.ToList(),
                new List<Milestone>(), null, Game.Modes.CAREER);
        }

        private static List<TimelineEntry> CheatRows(List<TimelineEntry> entries)
        {
            return entries.Where(e => e.Type == TimelineEntryType.Cheat).ToList();
        }

        private static bool InOverview(TimelineEntry e)
        {
            return TimelineWindowUI.IsEntryVisibleInView(TimelineWindowUI.TimelineTierFilterMode.Overview,
                e, false, true, true, true, null, null);
        }

        private static Recording Rec(string name, double start, double end, TerminalState? terminal,
            string evaCrew = null, string parentId = null, string id = null)
        {
            var rec = new Recording
            {
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                VesselName = name,
                TerminalStateValue = terminal,
                RecordingId = id ?? Guid.NewGuid().ToString("N"),
                EvaCrewName = evaCrew,
                ParentRecordingId = parentId,
            };
            return rec;
        }

        // ---------------- EVA and Board rows: Details only ----------------

        [Fact]
        public void EvaAndBoardRows_AreDetailsOnly_LaunchAndVesselSpawnStayInOverview()
        {
            var lander = Rec("Mun Lander", 100, 900, TerminalState.Landed, id: "lander");
            var eva = Rec("Jebediah Kerman", 300, 400, TerminalState.Boarded, "Jebediah Kerman", "lander");

            List<TimelineEntry> entries = TimelineBuilder.Build(new List<Recording> { lander, eva },
                new List<GameAction>(), new List<Milestone>(), null);

            TimelineEntry launch = entries.Single(e => e.DisplayText.StartsWith("Launch: Mun Lander"));
            TimelineEntry spawn = entries.Single(e => e.DisplayText.StartsWith("Spawn: Mun Lander"));
            TimelineEntry evaRow = entries.Single(e => e.DisplayText.StartsWith("EVA: Jebediah Kerman from Mun Lander"));
            TimelineEntry board = entries.Single(e => e.DisplayText == "Board: Jebediah Kerman (Mun Lander)");

            Assert.Equal(SignificanceTier.T1, launch.Tier);
            Assert.Equal(SignificanceTier.T1, spawn.Tier);
            Assert.Equal(SignificanceTier.T2, evaRow.Tier);
            Assert.Equal(SignificanceTier.T2, board.Tier);
            Assert.True(InOverview(launch));
            Assert.False(InOverview(evaRow));
            Assert.False(InOverview(board));
            Assert.True(TimelineWindowUI.IsEntryVisibleInView(TimelineWindowUI.TimelineTierFilterMode.Details,
                board, false, true, true, true, null, null));
        }

        [Fact]
        public void EvaKerbalLeftStanding_KeepsItsOverviewSpawnRow()
        {
            var eva = Rec("Valentina Kerman", 300, 400, TerminalState.Landed, "Valentina Kerman");

            List<TimelineEntry> entries = TimelineBuilder.Build(new List<Recording> { eva },
                new List<GameAction>(), new List<Milestone>(), null);

            Assert.Equal(SignificanceTier.T2, entries.Single(e => e.Type == TimelineEntryType.RecordingStart).Tier);
            Assert.Equal(SignificanceTier.T1, entries.Single(e => e.Type == TimelineEntryType.VesselSpawn).Tier);
        }

        [Fact]
        public void BoardedEvaWithoutParentName_IsStillDetailsOnly()
        {
            Assert.Equal(SignificanceTier.T2, TimelineEntryDisplay.GetVesselSpawnTier(true, TerminalState.Boarded));
            Assert.Equal(SignificanceTier.T1, TimelineEntryDisplay.GetVesselSpawnTier(false, TerminalState.Boarded));
            Assert.Equal(SignificanceTier.T1, TimelineEntryDisplay.GetVesselSpawnTier(true, TerminalState.Orbiting));
            Assert.Equal(SignificanceTier.T2, TimelineEntryDisplay.GetRecordingStartTier(true));
            Assert.Equal(SignificanceTier.T1, TimelineEntryDisplay.GetRecordingStartTier(false));
        }

        // ---------------- cheat rows ----------------

        [Fact]
        public void CheatRun_OneAfterTheOther_IsOnePinkOverviewRow()
        {
            List<TimelineEntry> entries = Build(
                Cheat(StockPool.Funds, 100000, 500.0),
                Cheat(StockPool.Science, 100, 503.0),
                Cheat(StockPool.Reputation, 10, 507.0));

            TimelineEntry row = Assert.Single(CheatRows(entries));
            Assert.Equal("Cheat: +100000 funds +100 sci +10 rep", row.DisplayText);
            Assert.Equal(500.0, row.UT);
            Assert.Equal(SignificanceTier.T1, row.Tier);
            Assert.True(row.IsCheat);
            Assert.True(row.IsPlayerAction);
            Assert.Equal(TimelineEntryDisplay.CheatColor, row.DisplayColor);
            Assert.Equal(3, row.CheatActions.Count);
            Assert.True(InOverview(row));
            Assert.Single(entries);
            Assert.Contains(logLines, l => l.Contains("[Timeline]") && l.Contains("Grouped 2 cheat row(s)"));
        }

        [Fact]
        public void SingleCheat_IsItsOwnCheatRow()
        {
            List<TimelineEntry> entries = Build(Cheat(StockPool.Funds, -750, 500.0));

            TimelineEntry row = Assert.Single(entries);
            Assert.Equal(TimelineEntryType.Cheat, row.Type);
            Assert.Equal("Cheat: -750 funds", row.DisplayText);
            Assert.Equal(SignificanceTier.T1, row.Tier);
        }

        [Fact]
        public void CheatsOfOneCurrency_ShowTheNetChange_CancelledReadsPlusZero()
        {
            TimelineEntry row = Assert.Single(Build(
                Cheat(StockPool.Funds, 12345, 500.0),
                Cheat(StockPool.Funds, -12345, 501.0),
                Cheat(StockPool.Science, 25, 502.0),
                Cheat(StockPool.Science, -7.5, 503.0)));
            Assert.Equal("Cheat: +0 funds +17.5 sci", row.DisplayText);
        }

        [Fact]
        public void CheatsMoreThanAMinuteApart_AreTwoRows()
        {
            List<TimelineEntry> rows = CheatRows(Build(
                Cheat(StockPool.Funds, 1000, 500.0),
                Cheat(StockPool.Funds, 2000, 500.0 + TimelineBuilder.CheatGroupMaxGapSeconds + 1.0)));
            Assert.Equal(2, rows.Count);
            Assert.Equal("Cheat: +1000 funds", rows[0].DisplayText);
            Assert.Equal("Cheat: +2000 funds", rows[1].DisplayText);
        }

        [Fact]
        public void CheatRun_GapMeasuredFromThePreviousCheat_NotTheFirst()
        {
            List<TimelineEntry> rows = CheatRows(Build(
                Cheat(StockPool.Funds, 1, 500.0),
                Cheat(StockPool.Funds, 1, 550.0),
                Cheat(StockPool.Funds, 1, 600.0)));
            TimelineEntry row = Assert.Single(rows);
            Assert.Equal("Cheat: +3 funds", row.DisplayText);
        }

        [Fact]
        public void AnotherRowBetweenTwoCheats_SplitsTheRun()
        {
            var milestone = new GameAction
            {
                UT = 502.0, Type = GameActionType.MilestoneAchievement, MilestoneId = "FirstLaunch",
                MilestoneFundsAwarded = 500f, ActionId = "m1", CaptureSequence = 1000,
            };
            List<TimelineEntry> entries = Build(
                Cheat(StockPool.Funds, 1000, 500.0),
                milestone,
                Cheat(StockPool.Science, 5, 504.0));
            List<TimelineEntry> rows = CheatRows(entries);
            Assert.Equal(2, rows.Count);
            Assert.Equal(3, entries.Count);
            Assert.Equal(TimelineEntryType.MilestoneAchievement, entries[1].Type);
        }

        [Fact]
        public void CountedAndNotCountedCheats_StayApart()
        {
            GameAction counted = Cheat(StockPool.Funds, 1000, 500.0);
            GameAction notCounted = Cheat(StockPool.Funds, -50000, 501.0);
            notCounted.Effective = false;
            List<TimelineEntry> rows = CheatRows(Build(counted, notCounted));
            Assert.Equal(2, rows.Count);
            Assert.Equal(SignificanceTier.T1, rows.Single(r => r.IsEffective).Tier);
            Assert.Equal(SignificanceTier.T2, rows.Single(r => !r.IsEffective).Tier);
        }

        [Fact]
        public void MissionIncomeAndUnreasonedEarnings_AreNotCheats()
        {
            var mission = new GameAction
            {
                UT = 500.0, Type = GameActionType.FundsEarning, FundsAwarded = 500f,
                FundsSource = FundsEarningSource.Other, IncomeReason = "Mission", ActionId = "mission",
            };
            var plain = new GameAction
            {
                UT = 501.0, Type = GameActionType.FundsEarning, FundsAwarded = 300f,
                FundsSource = FundsEarningSource.Other, ActionId = "plain",
            };
            List<TimelineEntry> entries = Build(mission, plain);
            Assert.Empty(CheatRows(entries));
            Assert.All(entries, e => Assert.False(e.IsCheat));
            Assert.Contains(entries, e => e.DisplayText == "Income (Mission) +500");
        }

        [Fact]
        public void OtherCheatStampedRows_AreDrawnPink_ButKeepTheirOwnRow()
        {
            var debugComplete = new GameAction
            {
                UT = 500.0, Type = GameActionType.ContractComplete, ContractId = "c1", ContractTitle = "Orbit the Mun",
                FundsReward = 1000f, IncomeReason = Cheating, ActionId = "debug-complete",
            };
            var made = new GameAction
            {
                UT = 501.0, Type = GameActionType.KerbalHire, KerbalName = "Bobbles Kerman",
                IncomeReason = Cheating, ActionId = "made",
            };
            List<TimelineEntry> entries = Build(debugComplete, made);
            Assert.Empty(CheatRows(entries));
            TimelineEntry complete = entries.Single(e => e.Type == TimelineEntryType.ContractComplete);
            TimelineEntry hire = entries.Single(e => e.Type == TimelineEntryType.KerbalHire);
            Assert.True(complete.IsCheat);
            Assert.True(hire.IsCheat);
            Assert.Equal(TimelineEntryDisplay.CheatColor, complete.DisplayColor);
            Assert.Null(complete.CheatActions);
        }

        [Theory]
        [InlineData(StockPool.Funds, 5000.0, true)]
        [InlineData(StockPool.Funds, -5000.0, true)]
        [InlineData(StockPool.Science, 12.5, true)]
        [InlineData(StockPool.Science, -12.5, true)]
        [InlineData(StockPool.Reputation, 3.0, true)]
        [InlineData(StockPool.Reputation, -3.0, true)]
        public void EveryCheatChangeRowShape_IsACheatCurrencyRow(StockPool pool, double delta, bool expected)
        {
            GameAction row = LiveOnlyIncome.BuildCheatChangeRow(pool, delta, 100.0);
            Assert.Equal(expected, TimelineEntryDisplay.IsCheatCurrencyChangeRow(row));
            StockPool readPool;
            double signed;
            Assert.True(TimelineEntryDisplay.TryGetCheatChange(row, out readPool, out signed));
            Assert.Equal(pool, readPool);
            Assert.Equal(delta, signed, 3);
        }

        [Fact]
        public void CheatStampedTechAndPartRows_AreNotCurrencyRows()
        {
            var tech = new GameAction
            {
                Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", Cost = 5f, IncomeReason = Cheating,
            };
            var part = new GameAction
            {
                Type = GameActionType.FundsSpending, FundsSpent = 100f,
                FundsSpendingSource = FundsSpendingSource.Other, IncomeReason = Cheating,
            };
            Assert.False(TimelineEntryDisplay.IsCheatCurrencyChangeRow(tech));
            Assert.False(TimelineEntryDisplay.IsCheatCurrencyChangeRow(part));
            Assert.True(TimelineEntryDisplay.IsCheatRow(tech));
        }

        [Theory]
        [InlineData(100000.0, 0, "+100000")]
        [InlineData(-750.4, 0, "-750")]
        [InlineData(7.5, 1, "+7.5")]
        [InlineData(-0.04, 1, "+0")]
        [InlineData(0.0, 1, "+0")]
        [InlineData(10.0, 1, "+10")]
        public void FormatSignedAmount_SignsAndRounds(double value, int decimals, string expected)
        {
            Assert.Equal(expected, TimelineEntryDisplay.FormatSignedAmount(value, decimals));
        }

        [Fact]
        public void GetCheatText_OrdersFundsScienceReputation()
        {
            string text = TimelineEntryDisplay.GetCheatText(new List<GameAction>
            {
                LiveOnlyIncome.BuildCheatChangeRow(StockPool.Reputation, 10, 1),
                LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, 100, 1),
                LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 100000, 1),
            });
            Assert.Equal("Cheat: +100000 funds +100 sci +10 rep", text);
        }
    }
}
