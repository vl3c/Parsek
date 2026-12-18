using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure takeover selectors of an uninstall gap (design-uninstall-gap-takeover.md
    /// section 2): what each category files at the reinstall moment, which rows count as Q2
    /// duplicates, the contract deadline hold, and the folded Timeline row's wording.
    /// </summary>
    public class UninstallGapTakeoverSelectTests
    {
        private const double LastSave = 1000.0;
        private const double Resume = 5000.0;

        private static GapTakeoverRecord Gap() => new GapTakeoverRecord("gap_t", Resume, LastSave);

        private static void AssertStamped(GameAction row)
        {
            Assert.Equal(Resume, row.UT);
            Assert.Equal("gap_t", row.TakeoverId);
            Assert.Null(row.RecordingId);
            Assert.True(row.IsGapTakeoverRow);
        }

        private static GameAction Accept(string id, double ut, double deadline = double.NaN, string type = "PartTest")
            => new GameAction { Type = GameActionType.ContractAccept, ContractId = id, UT = ut, DeadlineUT = deadline, ContractType = type, ContractTitle = "T " + id };

        // ---------------------------------------------------------------- Contracts

        [Fact]
        public void Contracts_FinishedInTheGap_GetTheMatchingOutcome()
        {
            var ledger = new List<GameAction>
            {
                Accept("c-done", 100), Accept("c-failed", 110), Accept("c-cancel", 120),
                Accept("c-still", 130), Accept("c-dropped", 140), Accept("c-modgone", 150, type: "RemovedModContract"),
                Accept("c-closed", 160),
                new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-closed", UT = 900 },
            };
            var finished = new List<UninstallGapTakeover.FinishedContract>
            {
                new UninstallGapTakeover.FinishedContract { Guid = "c-done", State = UninstallGapTakeover.FinishedState.Completed },
                new UninstallGapTakeover.FinishedContract { Guid = "c-failed", State = UninstallGapTakeover.FinishedState.Failed },
                new UninstallGapTakeover.FinishedContract { Guid = "c-cancel", State = UninstallGapTakeover.FinishedState.Cancelled },
            };
            List<GameAction> rows = UninstallGapTakeover.SelectContractOutcomes(
                Gap(), ledger, new[] { "c-still" }, finished, t => t != "RemovedModContract",
                out UninstallGapTakeover.SelectStats stats);

            Assert.Equal(6, stats.Observed);
            Assert.Equal(4, stats.Filed);
            Assert.Equal(1, stats.Skipped);
            Assert.Equal(GameActionType.ContractComplete, rows.Single(r => r.ContractId == "c-done").Type);
            Assert.Equal(GameActionType.ContractFail, rows.Single(r => r.ContractId == "c-failed").Type);
            Assert.Equal(GameActionType.ContractCancel, rows.Single(r => r.ContractId == "c-cancel").Type);
            Assert.Equal(GameActionType.ContractCancel, rows.Single(r => r.ContractId == "c-dropped").Type);
            Assert.DoesNotContain(rows, r => r.ContractId == "c-still" || r.ContractId == "c-modgone" || r.ContractId == "c-closed");
            foreach (GameAction r in rows)
            {
                AssertStamped(r);
                Assert.Equal(0f, r.FundsReward);
                Assert.Equal(0f, r.FundsPenalty);
            }
        }

        [Fact]
        public void Contracts_ExpiredBeforeTheLastSave_AreNotTheGapsToSettle()
        {
            var ledger = new List<GameAction> { Accept("c-old", 100, deadline: 800) };
            Assert.Empty(UninstallGapTakeover.LedgerActiveContractsAtResume(ledger, Gap()));
            ledger = new List<GameAction> { Accept("c-late", 100, deadline: 3000) };
            Assert.Single(UninstallGapTakeover.LedgerActiveContractsAtResume(ledger, Gap()));
        }

        [Fact]
        public void Contracts_GapDatedRowOfALiveContract_IsADuplicate()
        {
            var ledger = new List<GameAction>
            {
                Accept("c-live", 2000), Accept("c-before", 500),
            };
            Assert.Equal(1, UninstallGapTakeover.CountContractDuplicates(Gap(), ledger, new[] { "c-live", "c-before" }));
        }

        [Fact]
        public void DeadlineHold_OnlyForDeadlinesAfterTheLastParsekSave()
        {
            Assert.True(ContractsModule.IsDeadlineHeldForGapTakeover(1500.0, LastSave));
            Assert.False(ContractsModule.IsDeadlineHeldForGapTakeover(900.0, LastSave));
            Assert.False(ContractsModule.IsDeadlineHeldForGapTakeover(double.NaN, LastSave));
        }

        // ---------------------------------------------------------------- Tech

        [Fact]
        public void Tech_FilesNodesTheLedgerLacks_AtNoCost()
        {
            var ledger = new List<GameAction>
            {
                new GameAction { Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", UT = 2000 },
            };
            List<GameAction> rows = UninstallGapTakeover.SelectTech(Gap(),
                new[] { "start", "basicRocketry", "engineering101" }, new[] { "start" }, ledger,
                out UninstallGapTakeover.SelectStats stats);
            Assert.Equal(new[] { "basicRocketry", "engineering101" }, rows.Select(r => r.NodeId).ToArray());
            Assert.All(rows, r => { AssertStamped(r); Assert.Equal(0f, r.Cost); });
            Assert.Equal(3, stats.Observed);
            Assert.Equal(2, stats.Filed);
            Assert.Equal(1, stats.Duplicates);
        }

        [Fact]
        public void Tech_IsIdempotentOnceFiled()
        {
            List<GameAction> rows = UninstallGapTakeover.SelectTech(Gap(),
                new[] { "start", "engineering101" }, new[] { "start", "engineering101" }, null,
                out UninstallGapTakeover.SelectStats stats);
            Assert.Empty(rows);
            Assert.Equal(0, stats.Filed);
        }

        // ---------------------------------------------------------------- Facilities

        [Fact]
        public void Facilities_AboveTheLedgerLevel_GetAFreeUpgrade_BelowIsReported()
        {
            var ledger = new List<GameAction>
            {
                new GameAction { Type = GameActionType.FacilityUpgrade, FacilityId = "LaunchPad", ToLevel = 2, UT = 500 },
            };
            var live = new Dictionary<string, int> { { "LaunchPad", 3 }, { "VAB", 1 }, { "SPH", 2 }, { "Runway", 1 } };
            var install = new Dictionary<string, int> { { "Runway", 2 } };
            var below = new List<string>();
            Func<string, int> defaultLevel = id =>
            {
                bool fromInstall;
                return FacilityStatePatcher.ResolveDefaultFacilityLevel(id, install, out fromInstall);
            };
            List<GameAction> rows = UninstallGapTakeover.SelectFacilities(Gap(), live, ledger, ledger, defaultLevel, below,
                out UninstallGapTakeover.SelectStats stats);

            Assert.Equal(new[] { "LaunchPad", "SPH" }, rows.Select(r => r.FacilityId).ToArray());
            Assert.Equal(3, rows[0].ToLevel);
            Assert.Equal(2, rows[1].ToLevel);
            Assert.All(rows, r => { AssertStamped(r); Assert.Equal(0f, r.FacilityCost); });
            Assert.Single(below);
            Assert.StartsWith("Runway live=1 ledger=2", below[0]);
            Assert.Equal(1, stats.Skipped);
        }

        // ---------------------------------------------------------------- Milestones

        [Fact]
        public void Milestones_FileOneShotsNeitherSeedNorLedgerKnows()
        {
            var ledger = new List<GameAction>
            {
                new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = "Mun/Landing", UT = 3000 },
            };
            List<GameAction> rows = UninstallGapTakeover.SelectMilestones(Gap(),
                new[] { "FirstLaunch", "Kerbin/Orbit", "Mun/Flyby" }, new[] { "FirstLaunch" },
                new[] { "FirstLaunch", "Kerbin/Orbit", "Mun/Flyby", "Mun/Landing" }, ledger,
                out UninstallGapTakeover.SelectStats stats);
            Assert.Equal(new[] { "Kerbin/Orbit", "Mun/Flyby" }, rows.Select(r => r.MilestoneId).ToArray());
            Assert.All(rows, r =>
            {
                AssertStamped(r);
                Assert.Equal(GameActionType.MilestoneAchievement, r.Type);
                Assert.Equal(0f, r.MilestoneFundsAwarded);
                Assert.Equal(0f, r.MilestoneRepAwarded);
                Assert.Equal(0f, r.MilestoneScienceAwarded);
            });
            Assert.Equal(2, stats.Filed);
            Assert.Equal(1, stats.Duplicates);
        }

        // ---------------------------------------------------------------- Subjects

        [Fact]
        public void Subjects_FileTheGainOverTheSeed()
        {
            PreLedgerSubjectSeed now = PreLedgerSubjectSeed.CreateCaptured(new[]
            {
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>("a", new PreLedgerSubjectSeed.Entry { Science = 10, Cap = 20 }),
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>("b", new PreLedgerSubjectSeed.Entry { Science = 5, Cap = 8 }),
            });
            PreLedgerSubjectSeed seed = PreLedgerSubjectSeed.CreateCaptured(new[]
            {
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>("a", new PreLedgerSubjectSeed.Entry { Science = 4, Cap = 20 }),
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>("b", new PreLedgerSubjectSeed.Entry { Science = 5, Cap = 8 }),
            });
            List<GameAction> rows = UninstallGapTakeover.SelectSubjects(Gap(), now, seed, null,
                out UninstallGapTakeover.SelectStats stats);
            GameAction row = Assert.Single(rows);
            AssertStamped(row);
            Assert.Equal("a", row.SubjectId);
            Assert.Equal(6.0, (double)row.ScienceAwarded, 3);
            Assert.Equal(20.0, (double)row.SubjectMaxValue, 3);
            Assert.Equal(2, stats.Observed);
        }

        // ---------------------------------------------------------------- Strategies

        [Fact]
        public void Strategies_ManagedOnesFollowStock_UnmanagedStayStocks()
        {
            var ledger = new List<GameAction>
            {
                new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "OutsourcedRD", UT = 100 },
                new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "PatentsLicensing", UT = 100 },
                new GameAction { Type = GameActionType.StrategyDeactivate, StrategyId = "PatentsLicensing", UT = 200 },
            };
            var stock = new List<UninstallGapTakeover.LiveStrategy>
            {
                new UninstallGapTakeover.LiveStrategy { Id = "OutsourcedRD", IsActive = false },
                new UninstallGapTakeover.LiveStrategy { Id = "PatentsLicensing", IsActive = true, Factor = 0.25f,
                    Source = StrategyResource.Science, Target = StrategyResource.Funds },
                new UninstallGapTakeover.LiveStrategy { Id = "UnpaidResearch", IsActive = true },
            };
            List<GameAction> rows = UninstallGapTakeover.SelectStrategies(Gap(), stock, ledger, ledger,
                out UninstallGapTakeover.SelectStats stats);
            Assert.Equal(2, rows.Count);
            GameAction off = rows.Single(r => r.StrategyId == "OutsourcedRD");
            Assert.Equal(GameActionType.StrategyDeactivate, off.Type);
            GameAction on = rows.Single(r => r.StrategyId == "PatentsLicensing");
            Assert.Equal(GameActionType.StrategyActivate, on.Type);
            Assert.Equal(0.25f, on.Commitment);
            Assert.Equal(StrategyResource.Science, on.SourceResource);
            Assert.Equal(0f, on.SetupCost);
            Assert.All(rows, AssertStamped);
            Assert.Equal(3, stats.Observed);
        }

        // ---------------------------------------------------------------- Kerbals

        [Fact]
        public void Kerbals_HiredInTheGap_GetAFreeHireWithTheirStats()
        {
            var ledger = new List<GameAction>
            {
                new GameAction { Type = GameActionType.KerbalHire, KerbalName = "Bill Kerman", UT = 50 },
                new GameAction { Type = GameActionType.KerbalHire, KerbalName = "Newer Kerman", ReplacesKerbal = "Old Kerman", UT = 60 },
            };
            var roster = new List<UninstallGapTakeover.LiveKerbal>
            {
                new UninstallGapTakeover.LiveKerbal { Name = "Bill Kerman", AvailableOrAssigned = true },
                new UninstallGapTakeover.LiveKerbal { Name = "Old Kerman", AvailableOrAssigned = true },
                new UninstallGapTakeover.LiveKerbal { Name = "Jeb Kerman", AvailableOrAssigned = true },
                new UninstallGapTakeover.LiveKerbal { Name = "Gap Kerman", Trait = "Scientist", Gender = "Female",
                    Level = 2, Courage = 0.4f, Stupidity = 0.6f, AvailableOrAssigned = true },
                new UninstallGapTakeover.LiveKerbal { Name = "Dead Kerman", AvailableOrAssigned = false },
            };
            List<GameAction> rows = UninstallGapTakeover.SelectKerbals(Gap(), roster, ledger, new[] { "Jeb Kerman" },
                out UninstallGapTakeover.SelectStats stats);
            GameAction row = Assert.Single(rows);
            AssertStamped(row);
            Assert.Equal("Gap Kerman", row.KerbalName);
            Assert.Equal("Scientist", row.KerbalRole);
            Assert.Equal("Female", row.KerbalGender);
            Assert.Equal(2, row.KerbalLevel);
            Assert.Equal(0f, row.HireCost);
            Assert.Equal(4, stats.Observed);
        }

        // ---------------------------------------------------------------- Timeline row

        [Fact]
        public void TimelineText_NamesTheAmountsAndTheCounts()
        {
            var rows = new List<GameAction>
            {
                new GameAction { Type = GameActionType.StockPoolAdjustment, AdjustmentPool = StockPool.Funds, AdjustmentAmount = 48200 },
                new GameAction { Type = GameActionType.StockPoolAdjustment, AdjustmentPool = StockPool.Reputation, AdjustmentAmount = -3 },
                new GameAction { Type = GameActionType.ScienceEarning, ScienceAwarded = 120 },
                new GameAction { Type = GameActionType.ContractComplete },
                new GameAction { Type = GameActionType.ContractCancel },
                new GameAction { Type = GameActionType.ScienceSpending },
                new GameAction { Type = GameActionType.FacilityUpgrade },
            };
            string text = TimelineEntryDisplay.GetGapTakeoverText(rows);
            Assert.StartsWith("Parsek resumed: +", text);
            Assert.Contains("funds", text);
            Assert.Contains("+120 science", text);
            Assert.Contains("-3 reputation", text);
            Assert.Contains("; took over 2 contracts, 1 tech, 1 upgrade", text);
        }

        [Fact]
        public void TimelineText_NothingChanged_IsNoRow()
        {
            var rows = new List<GameAction>
            {
                new GameAction { Type = GameActionType.StockPoolAdjustment, AdjustmentPool = StockPool.Funds, AdjustmentAmount = 0 },
            };
            Assert.Null(TimelineEntryDisplay.GetGapTakeoverText(rows));
            Assert.Null(TimelineEntryDisplay.GetGapTakeoverText(new List<GameAction>()));
        }

        [Fact]
        public void TimelineEntries_OneRowPerTakeover_AtTheReinstallMoment()
        {
            var byTakeover = new Dictionary<string, List<GameAction>>
            {
                { "gap_t", new List<GameAction> { new GameAction { Type = GameActionType.KerbalHire, UT = Resume } } },
                { "gap_empty", new List<GameAction> { new GameAction { Type = GameActionType.StockPoolAdjustment, UT = 7 } } },
            };
            var entries = new List<TimelineEntry>();
            int added = TimelineBuilder.AddGapTakeoverEntries(byTakeover, new[] { Gap() }, entries);
            Assert.Equal(1, added);
            TimelineEntry e = Assert.Single(entries);
            Assert.Equal(Resume, e.UT);
            Assert.Equal("Parsek resumed: took over 1 kerbal", e.DisplayText);
        }
    }
}
