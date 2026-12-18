using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 8 (2026-12-18), per category: when the uninstall gap repeats a result a
    /// committed row dated after the last Parsek save has, the timeline's version counts
    /// (narrowed by owner ruling 9 for tech, facilities, contract endings and strategy changes
    /// the timeline makes after the reinstall: GapKeptNowTests). The
    /// gap's copy is not taken over, the reward stock paid for it is removed where Parsek can
    /// tell its amount (contracts: stock's completion rewards; milestones: the committed row's
    /// amounts; subjects: the overlap of the two gains), costs stay spent, and a kerbal who
    /// died in the gap and whom a later committed flight uses stays dead (that flight only
    /// replays). The pool effect of the removal rows is pinned by GapDuplicateRewardPoolTests.
    /// </summary>
    [Collection("Sequential")]
    public class GapDuplicateSelectTests : IDisposable
    {
        private const double LastSave = 1000.0;
        private const double Resume = 5000.0;
        private readonly List<string> logLines = new List<string>();

        public GapDuplicateSelectTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            Ledger.ResetForTesting();
        }

        public void Dispose()
        {
            Ledger.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GapTakeoverRecord Gap() => new GapTakeoverRecord("gap_d", Resume, LastSave);

        private static GameAction Accept(string id, double ut)
            => new GameAction { Type = GameActionType.ContractAccept, ContractId = id, UT = ut, ContractType = "PartTest", ContractTitle = "T " + id };

        private static UninstallGapTakeover.FinishedContract Done(string id, double funds, double sci = 0, double rep = 0,
            double finishedAt = 3000, UninstallGapTakeover.FinishedState state = UninstallGapTakeover.FinishedState.Completed)
            => new UninstallGapTakeover.FinishedContract
            {
                Guid = id, State = state, DateFinished = finishedAt,
                FundsCompletion = funds, ScienceCompletion = sci, ReputationCompletion = rep,
            };

        // ---------------------------------------------------------------- the window

        [Fact]
        public void LaterCommittedRow_IsAfterTheLastSave_AndNotATakeoverRow()
        {
            GapTakeoverRecord gap = Gap();
            Assert.False(UninstallGapTakeover.IsLaterCommittedRow(gap, new GameAction { UT = 900 }));
            Assert.False(UninstallGapTakeover.IsLaterCommittedRow(gap, new GameAction { UT = LastSave }));
            Assert.True(UninstallGapTakeover.IsLaterCommittedRow(gap, new GameAction { UT = 3000 }));
            Assert.True(UninstallGapTakeover.IsLaterCommittedRow(gap, new GameAction { UT = 8000 }));
            Assert.False(UninstallGapTakeover.IsLaterCommittedRow(gap, new GameAction { UT = Resume, TakeoverId = "gap_d" }));
        }

        // ---------------------------------------------------------------- Contracts

        // catches: a contract the committed timeline ends inside the gap (before the
        // reinstall) being closed again by a gap outcome row. A row dated after the reinstall
        // keeps the gap's outcome now instead (owner ruling 9, GapKeptNowTests).
        [Fact]
        public void Contracts_EndedByTheTimelineInsideTheGap_GetNoGapOutcome()
        {
            var ledger = new List<GameAction>
            {
                Accept("c-later", 100), Accept("c-plain", 110),
                new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-later", UT = 3000, RecordingId = "rec" },
            };
            var finished = new List<UninstallGapTakeover.FinishedContract> { Done("c-later", 500), Done("c-plain", 500) };
            List<GameAction> rows = UninstallGapTakeover.SelectContractOutcomes(
                Gap(), ledger, new string[0], finished, t => true, out UninstallGapTakeover.SelectStats stats);

            GameAction row = Assert.Single(rows);
            Assert.Equal("c-plain", row.ContractId);
            Assert.Equal(1, stats.Filed);
            Assert.Equal(0, stats.KeptNow);
        }

        [Fact]
        public void Contracts_DuplicateRewards_AreStocksCompletionRewards_OfContractsTheTimelineEndsLater()
        {
            var effective = new List<GameAction>
            {
                new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-in-gap", UT = 3000, RecordingId = "rec" },
                new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-after", UT = 8000, RecordingId = "rec" },
                new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-old-date", UT = 8000, RecordingId = "rec" },
                new GameAction { Type = GameActionType.ContractFail, ContractId = "c-failed", UT = 8000, RecordingId = "rec" },
                new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-zero", UT = 8000, RecordingId = "rec" },
                new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-before", UT = 900, RecordingId = "rec" },
            };
            var finished = new List<UninstallGapTakeover.FinishedContract>
            {
                Done("c-in-gap", 1000, sci: 5, rep: 10),
                Done("c-after", 2000),
                Done("c-old-date", 3000, finishedAt: 950),
                Done("c-failed", 4000, state: UninstallGapTakeover.FinishedState.Failed),
                Done("c-zero", 0),
                Done("c-before", 5000),
                Done("c-untouched", 6000),
            };
            List<UninstallGapTakeover.DuplicateReward> dups =
                UninstallGapTakeover.SelectContractDuplicateRewards(Gap(), effective, finished);

            Assert.Equal(new[] { "c-after", "c-in-gap" }, dups.Select(d => d.Identity).ToArray());
            UninstallGapTakeover.DuplicateReward inGap = dups.Single(d => d.Identity == "c-in-gap");
            Assert.Equal(1000.0, inGap.Funds, 6);
            Assert.Equal(5.0, inGap.Science, 6);
            Assert.Equal(10.0, inGap.Reputation, 6);
            Assert.Equal(GapTakeoverRecord.Contracts, inGap.Category);
        }

        // ---------------------------------------------------------------- Tech / facilities / strategies (costs)

        // catches: a node the timeline researches inside the gap (before the reinstall) taken
        // over again as free. One researched after the reinstall is kept now (owner ruling 9,
        // GapKeptNowTests).
        [Fact]
        public void Tech_ResearchedByTheTimelineInsideTheGap_IsNotTakenOver()
        {
            var ledger = new List<GameAction>
            {
                new GameAction { Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", UT = 3000, RecordingId = "rec", Cost = 5f },
            };
            // The tech patch's target at ResumeUT holds the timeline's node already.
            List<GameAction> rows = UninstallGapTakeover.SelectTech(Gap(),
                new[] { "start", "basicRocketry", "engineering101" }, new[] { "start", "basicRocketry" }, ledger,
                out UninstallGapTakeover.SelectStats stats, ledger);
            Assert.Equal(new[] { "engineering101" }, rows.Select(r => r.NodeId).ToArray());
            Assert.Equal(1, stats.Duplicates);
            Assert.Equal(1, stats.Filed);
            Assert.Equal(0, stats.KeptNow);
        }

        [Fact]
        public void Facilities_UpgradedByTheTimelineInsideTheGap_AreNotTakenOverAgain()
        {
            var ledger = new List<GameAction>
            {
                new GameAction { Type = GameActionType.FacilityUpgrade, FacilityId = "LaunchPad", ToLevel = 2, UT = 3000, RecordingId = "rec" },
                new GameAction { Type = GameActionType.FacilityUpgrade, FacilityId = "VAB", ToLevel = 2, UT = 3000, RecordingId = "rec" },
            };
            var live = new Dictionary<string, int> { { "LaunchPad", 2 }, { "VAB", 3 } };
            List<GameAction> rows = UninstallGapTakeover.SelectFacilities(Gap(), live, ledger, ledger, id => 1,
                new List<string>(), out UninstallGapTakeover.SelectStats stats);
            GameAction row = Assert.Single(rows);
            Assert.Equal("VAB", row.FacilityId);
            Assert.Equal(3, row.ToLevel);
            Assert.Equal(2, stats.Duplicates);
            Assert.Equal(0, stats.KeptNow);
        }

        [Fact]
        public void Strategies_TheSameChangeInsideTheGap_IsNotTakenOverAgain()
        {
            var ledger = new List<GameAction>
            {
                new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "OutsourcedRD", UT = 3000, RecordingId = "rec" },
                new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "PatentsLicensing", UT = 100 },
            };
            var stock = new List<UninstallGapTakeover.LiveStrategy>
            {
                new UninstallGapTakeover.LiveStrategy { Id = "OutsourcedRD", IsActive = true },
                new UninstallGapTakeover.LiveStrategy { Id = "PatentsLicensing", IsActive = false },
            };
            List<GameAction> rows = UninstallGapTakeover.SelectStrategies(Gap(), stock, ledger, ledger,
                out UninstallGapTakeover.SelectStats stats);
            GameAction row = Assert.Single(rows);
            Assert.Equal("PatentsLicensing", row.StrategyId);
            Assert.Equal(GameActionType.StrategyDeactivate, row.Type);
            Assert.Equal(0, stats.KeptNow);
        }

        // ---------------------------------------------------------------- Milestones

        [Fact]
        public void Milestones_DuplicateRewards_AreTheEarliestLaterCommittedRowsAmounts()
        {
            var effective = new List<GameAction>
            {
                new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = "Mun/Landing", UT = 9000,
                    MilestoneFundsAwarded = 999f, RecordingId = "rec2" },
                new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = "Mun/Landing", UT = 3000,
                    MilestoneFundsAwarded = 2000f, MilestoneRepAwarded = 4f, MilestoneScienceAwarded = 1f, RecordingId = "rec" },
                new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = "Mun/Orbit", UT = 8000,
                    MilestoneFundsAwarded = 700f, RecordingId = "rec" },
                new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = "FirstLaunch", UT = 8000,
                    MilestoneFundsAwarded = 100f, RecordingId = "rec" },
                new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = "Kerbin/Orbit", UT = 900,
                    MilestoneFundsAwarded = 300f, RecordingId = "rec0" },
                new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = "Kerbin/Orbit", UT = 8000,
                    MilestoneFundsAwarded = 300f, RecordingId = "rec" },
                new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = "Minmus/Flyby", UT = 8000,
                    MilestoneFundsAwarded = 500f, RecordingId = "rec" },
            };
            List<UninstallGapTakeover.DuplicateReward> dups = UninstallGapTakeover.SelectMilestoneDuplicateRewards(
                Gap(), effective,
                new[] { "Mun/Landing", "Mun/Orbit", "FirstLaunch", "Kerbin/Orbit" },
                new[] { "FirstLaunch" });

            Assert.Equal(new[] { "Mun/Landing", "Mun/Orbit" }, dups.Select(d => d.Identity).ToArray());
            UninstallGapTakeover.DuplicateReward landing = dups[0];
            Assert.Equal(2000.0, landing.Funds, 6);
            Assert.Equal(4.0, landing.Reputation, 6);
            Assert.Equal(1.0, landing.Science, 6);
        }

        // ---------------------------------------------------------------- Subjects

        [Fact]
        public void Subjects_DuplicateIsTheOverlapOfTheGapsGainAndTheLaterRows()
        {
            PreLedgerSubjectSeed beforeGap = PreLedgerSubjectSeed.CreateCaptured(new[]
            {
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>("a", new PreLedgerSubjectSeed.Entry { Science = 10, Cap = 20 }),
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>("b", new PreLedgerSubjectSeed.Entry { Science = 3, Cap = 20 }),
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>("c", new PreLedgerSubjectSeed.Entry { Science = 4, Cap = 20 }),
            });
            PreLedgerSubjectSeed seed = PreLedgerSubjectSeed.CreateCaptured(new[]
            {
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>("a", new PreLedgerSubjectSeed.Entry { Science = 2, Cap = 20 }),
            });
            var effective = new List<GameAction>
            {
                new GameAction { Type = GameActionType.ScienceEarning, SubjectId = "a", ScienceAwarded = 5f, UT = 3000, RecordingId = "r" },
                new GameAction { Type = GameActionType.ScienceEarning, SubjectId = "b", ScienceAwarded = 6f, UT = 8000, RecordingId = "r" },
                new GameAction { Type = GameActionType.ScienceEarning, SubjectId = "c", ScienceAwarded = 6f, UT = 900, RecordingId = "r" },
            };
            List<UninstallGapTakeover.DuplicateReward> dups =
                UninstallGapTakeover.SelectSubjectDuplicateRewards(Gap(), beforeGap, seed, effective);

            Assert.Equal(new[] { "a", "b" }, dups.Select(d => d.Identity).ToArray());
            Assert.Equal(5.0, dups[0].Science, 6); // gain 8, later 5
            Assert.Equal(3.0, dups[1].Science, 6); // gain 3, later 6
        }

        // ---------------------------------------------------------------- The removal rows

        [Fact]
        public void RemovalRows_OneNegativeAdjustmentPerPool_StampedAtTheReinstall()
        {
            var rewards = new List<UninstallGapTakeover.DuplicateReward>
            {
                new UninstallGapTakeover.DuplicateReward { Identity = "x", Funds = 1000, Science = 2, Reputation = 0 },
                new UninstallGapTakeover.DuplicateReward { Identity = "y", Funds = 500 },
            };
            List<GameAction> rows = UninstallGapTakeover.BuildDuplicateRemovalRows(Gap(), rewards, null);

            Assert.Equal(2, rows.Count);
            GameAction f = rows.Single(r => r.AdjustmentPool == StockPool.Funds);
            Assert.Equal(-1500.0, f.AdjustmentAmount, 6);
            Assert.Equal(-2.0, rows.Single(r => r.AdjustmentPool == StockPool.Science).AdjustmentAmount, 6);
            Assert.All(rows, r =>
            {
                Assert.Equal(GameActionType.StockPoolAdjustment, r.Type);
                Assert.Equal(Resume, r.UT);
                Assert.Equal("gap_d", r.TakeoverId);
                Assert.Null(r.RecordingId);
            });
            Assert.Empty(UninstallGapTakeover.BuildDuplicateRemovalRows(Gap(), new List<UninstallGapTakeover.DuplicateReward>(), null));
        }

        [Fact]
        public void RemovalRows_ReputationGoesThroughStocksCurve()
        {
            var rewards = new List<UninstallGapTakeover.DuplicateReward>
            {
                new UninstallGapTakeover.DuplicateReward { Identity = "x", Reputation = 50 },
            };
            GameAction nominal = Assert.Single(UninstallGapTakeover.BuildDuplicateRemovalRows(Gap(), rewards, null));
            Assert.Equal(-50.0, nominal.AdjustmentAmount, 6);

            GameAction curved = Assert.Single(UninstallGapTakeover.BuildDuplicateRemovalRows(
                Gap(), rewards, LedgerOrchestrator.GapReputationCurveAt(800.0)));
            double expected = ReputationModule.ApplyReputationCurve(50f, 750f).actualDelta;
            Assert.Equal(-expected, curved.AdjustmentAmount, 4);
            Assert.True(Math.Abs(curved.AdjustmentAmount) < 50.0, "high reputation earns less than nominal");
            Assert.Null(LedgerOrchestrator.GapReputationCurveAt(double.NaN));
        }

        // ---------------------------------------------------------------- Kerbals

        [Fact]
        public void Kerbals_DeadInTheGap_AndUsedByALaterCommittedFlight_AreListed()
        {
            var effective = new List<GameAction>
            {
                new GameAction { Type = GameActionType.KerbalAssignment, KerbalName = "Bill Kerman", UT = 8000, RecordingId = "r" },
                new GameAction { Type = GameActionType.KerbalAssignment, KerbalName = "Bob Kerman", UT = 3000, RecordingId = "r" },
                new GameAction { Type = GameActionType.KerbalAssignment, KerbalName = "Jeb Kerman", UT = 8000, RecordingId = "r" },
                new GameAction { Type = GameActionType.KerbalAssignment, KerbalName = "Val Kerman", UT = 900, RecordingId = "r" },
                new GameAction { Type = GameActionType.KerbalAssignment, KerbalName = "Gus Kerman", UT = 8000 },
            };
            var roster = new List<UninstallGapTakeover.LiveKerbal>
            {
                new UninstallGapTakeover.LiveKerbal { Name = "Bill Kerman", DeadOrMissing = true },
                new UninstallGapTakeover.LiveKerbal { Name = "Bob Kerman", DeadOrMissing = true },
                new UninstallGapTakeover.LiveKerbal { Name = "Jeb Kerman", AvailableOrAssigned = true },
                new UninstallGapTakeover.LiveKerbal { Name = "Val Kerman", DeadOrMissing = true },
                new UninstallGapTakeover.LiveKerbal { Name = "Gus Kerman", DeadOrMissing = true },
            };
            Assert.Equal(new[] { "Bill Kerman", "Bob Kerman" },
                UninstallGapTakeover.SelectKerbalsDeadInGap(Gap(), roster, effective).ToArray());
        }

        [Fact]
        public void DeadInGap_IsReadAcrossTheSavesTakeovers()
        {
            GapTakeoverRecord a = Gap();
            Assert.True(a.AddDeadInGap("Bill Kerman"));
            Assert.False(a.AddDeadInGap("Bill Kerman"));
            Assert.False(a.AddDeadInGap(""));
            var records = new List<GapTakeoverRecord> { new GapTakeoverRecord("gap_0", 500, 100), a };
            Assert.True(UninstallGapTakeover.IsKerbalDeadInGap(records, "Bill Kerman"));
            Assert.False(UninstallGapTakeover.IsKerbalDeadInGap(records, "Jeb Kerman"));
            Assert.False(UninstallGapTakeover.IsKerbalDeadInGap(null, "Bill Kerman"));
            Assert.Equal(new[] { "Bill Kerman" },
                UninstallGapTakeover.FindDeadInGap(records, new[] { "Jeb Kerman", "Bill Kerman", "Bill Kerman" }).ToArray());
        }

        [Fact]
        public void DeadInGap_RoundTripsThroughTheRecordNode()
        {
            GapTakeoverRecord a = Gap();
            a.AddDeadInGap("Bill Kerman");
            a.AddDeadInGap("Val Kerman");
            var root = new ConfigNode("LEDGER");
            a.SerializeInto(root);
            GapTakeoverRecord back = Assert.Single(GapTakeoverRecord.LoadFrom(root, out int malformed));
            Assert.Equal(0, malformed);
            Assert.Equal(new[] { "Bill Kerman", "Val Kerman" }, back.DeadInGap.ToArray());

            // A record written before the key existed reads with nobody dead.
            var old = new ConfigNode("LEDGER");
            Gap().SerializeInto(old);
            Assert.Empty(Assert.Single(GapTakeoverRecord.LoadFrom(old, out malformed)).DeadInGap);
        }

        // catches: the committed flight of a kerbal who died in the gap spawning its vessel at
        // the end (and with it the kerbal alive again).
        [Fact]
        public void Spawn_IsRefusedForACrewMemberWhoDiedInTheGap_WithItsLogLine()
        {
            GapTakeoverRecord gap = Gap();
            gap.AddDeadInGap("Bill Kerman");
            Ledger.AddGapTakeover(gap);

            Assert.True(VesselSpawner.IsSpawnRefusedForGapDeadCrew(new[] { "Jeb Kerman", "Bill Kerman" }, "test"));
            Assert.Contains(logLines, l => l.Contains("[Spawner]") && l.Contains("Spawn refused (test): Bill Kerman")
                && l.Contains("died while Parsek was uninstalled and stays dead"));
            Assert.False(VesselSpawner.IsSpawnRefusedForGapDeadCrew(new[] { "Jeb Kerman" }, "test"));

            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddNode("PART").AddValue("crew", "Bill Kerman");
            Assert.True(VesselSpawner.ShouldBlockSpawnForDeadCrewInSnapshot(snapshot, out List<string> crew));
            Assert.Equal(new[] { "Bill Kerman" }, crew.ToArray());

            var eva = new Recording { RecordingId = "eva", EvaCrewName = "Bill Kerman", VesselSnapshot = new ConfigNode("VESSEL") };
            Assert.True(VesselSpawner.TryAbandonEndOfRecordingSpawnForDeadCrew(eva, 3));
            Assert.True(eva.SpawnAbandoned);
        }
    }
}
