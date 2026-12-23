using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo GAP-TAKEOVER-REMAINING, buildings: a building the ledger holds destroyed that the
    /// player repaired while Parsek was uninstalled was knocked down again by the first building
    /// patch after the reinstall (<c>FacilityStatePatcher.PatchLiveDestructionState</c> folds the
    /// ledger at now), and one destroyed in the gap after a recorded repair was repaired for
    /// free. The takeover now files stock's state at the reinstall. The cells run the takeover,
    /// then ask the patch's own fold and decision what it would do to the live building.
    /// </summary>
    [Collection("Sequential")]
    public class GapBuildingTakeoverTests : IDisposable
    {
        private const double LastSaveUT = 300.0;
        private const double ResumeUT = 900.0;
        private const string Pad = "SpaceCenter/LaunchPad/Facility/LaunchPadMedium/ksp_pad_launchPad";
        private readonly List<string> logLines = new List<string>();

        public GapBuildingTakeoverTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetUninstallGapSeamsForTesting();
            LedgerOrchestrator.GapFacilityLevelsForTesting = () => new Dictionary<string, int> { { "SpaceCenter/LaunchPad", 1 } };
        }

        public void Dispose()
        {
            LedgerOrchestrator.ResetUninstallGapSeamsForTesting();
            Ledger.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GameAction Row(GameActionType type, double ut, float cost = 0f)
        {
            return new GameAction { Type = type, FacilityId = Pad, UT = ut, FacilityCost = cost };
        }

        private static StockBuildingProbe Saved(string id, bool intact)
            => new StockBuildingProbe { Id = id, SavedIntact = intact ? "True" : "False" };

        private static GapTakeoverRecord OpenFacilitiesGap()
        {
            var gap = new GapTakeoverRecord("gap_b", ResumeUT, LastSaveUT);
            foreach (string c in GapTakeoverRecord.AllCategories)
                if (c != GapTakeoverRecord.Facilities)
                    gap.MarkCaptured(c, 0);
            return gap;
        }

        private static int TakeOver(IEnumerable<GameAction> committed, params StockBuildingProbe[] stock)
        {
            Ledger.AddActions(committed, LedgerRowWriter.StockApplied);
            Ledger.AddGapTakeover(OpenFacilitiesGap());
            LedgerOrchestrator.GapBuildingsForTesting = () => stock.ToList();
            return LedgerOrchestrator.EnsureUninstallGapTakeover(false);
        }

        /// <summary>What the live building patch does to the pad at <paramref name="now"/>.</summary>
        private static FacilityStatePatcher.DestructionPatchAction PatchAt(double now, bool livePadIntact)
        {
            bool destroyed;
            if (!FacilityStatePatcher.ComputeBuildingDestroyedAtUt(EffectiveState.ComputeELS(), now)
                    .TryGetValue(Pad, out destroyed))
                return FacilityStatePatcher.DestructionPatchAction.None;
            return FacilityStatePatcher.ResolveDestructionPatch(destroyed, livePadIntact, !livePadIntact);
        }

        // Fails if: a pad the player paid to repair without Parsek is demolished after the reinstall.
        [Fact]
        public void RepairedInTheGap_IsNotKnockedDownAgain()
        {
            Assert.Equal(1, TakeOver(new[] { Row(GameActionType.FacilityDestruction, 200.0) }, Saved(Pad, intact: true)));

            Assert.Equal(FacilityStatePatcher.DestructionPatchAction.None, PatchAt(ResumeUT, livePadIntact: true));
            GameAction row = Ledger.Actions.Single(a => a.IsGapTakeoverRow);
            Assert.Equal(GameActionType.FacilityRepair, row.Type);
            Assert.Equal(ResumeUT, row.UT);
            Assert.Equal(0f, row.FacilityCost);
            Assert.Null(Ledger.OpenGapTakeover);
            Assert.Contains(logLines, l => l.Contains("[UninstallGap]") && l.Contains("took over facilities")
                && l.Contains("ids=[" + Pad + "->repaired]"));
        }

        // The mirror. Fails if: a pad destroyed without Parsek is rebuilt for free.
        [Fact]
        public void DestroyedInTheGap_AfterARecordedRepair_IsNotRepairedForFree()
        {
            Assert.Equal(1, TakeOver(new[]
            {
                Row(GameActionType.FacilityDestruction, 200.0),
                Row(GameActionType.FacilityRepair, 250.0, 7500f),
            }, Saved(Pad, intact: false)));

            Assert.Equal(FacilityStatePatcher.DestructionPatchAction.None, PatchAt(ResumeUT, livePadIntact: false));
            Assert.Equal(GameActionType.FacilityDestruction, Ledger.Actions.Single(a => a.IsGapTakeoverRow).Type);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StockAgreesWithTheLedger_FilesNothing(bool repairedBeforeTheGap)
        {
            var committed = new List<GameAction> { Row(GameActionType.FacilityDestruction, 200.0) };
            if (repairedBeforeTheGap)
                committed.Add(Row(GameActionType.FacilityRepair, 250.0, 7500f));

            Assert.Equal(0, TakeOver(committed, Saved(Pad, intact: repairedBeforeTheGap)));
            Assert.Null(Ledger.OpenGapTakeover);
        }

        // Owner ruling 8: a committed flight's collapse dated inside the gap is the timeline's; the
        // pad still stands in stock only because nothing replayed it.
        [Fact]
        public void ACommittedCollapseInsideTheGap_StaysTheTimelines()
        {
            Assert.Equal(0, TakeOver(new[] { Row(GameActionType.FacilityDestruction, 600.0) }, Saved(Pad, intact: true)));
            Assert.Equal(FacilityStatePatcher.DestructionPatchAction.Demolish, PatchAt(ResumeUT, livePadIntact: true));
        }

        // Owner ruling 9: the timeline repairs the same pad later. It is intact from now on, and the
        // later row finds it intact, so it charges nothing.
        [Fact]
        public void ARepairTheTimelineAlsoMakesLater_IsKeptNow()
        {
            TakeOver(new[]
            {
                Row(GameActionType.FacilityDestruction, 200.0),
                Row(GameActionType.FacilityRepair, 2000.0, 7500f),
            }, Saved(Pad, intact: true));

            Assert.Equal(FacilityStatePatcher.DestructionPatchAction.None, PatchAt(ResumeUT, livePadIntact: true));
            Assert.False(FacilityStatePatcher.ComputeBuildingDestroyedAtUt(EffectiveState.ComputeELS(), 1999.0)[Pad]);
            Assert.False(FundsModule.ShouldChargeFacilityRepair(false));
            Assert.Contains(logLines, l => l.Contains("[UninstallGap]")
                && l.Contains("facilities: kept the gap's result now for 1 result(s)"));
        }

        // Stock's scenario loads after Parsek's: until it has, the category waits (which also holds
        // the building patch), and a ledger with no building row never waits for it.
        [Fact]
        public void StockBuildingsNotLoaded_WaitsOnlyWhenTheLedgerNamesOne()
        {
            Assert.Equal(0, TakeOver(new[] { Row(GameActionType.FacilityDestruction, 200.0) }));
            Assert.True(UninstallGapTakeover.SkipPatchWhilePending(
                Ledger.OpenGapTakeover, GapTakeoverRecord.Facilities, "PatchFacilities"));
            Assert.Contains(logLines, l => l.Contains("deferring facilities: stock's building states are not loaded"));

            LedgerOrchestrator.GapBuildingsForTesting = () => new List<StockBuildingProbe> { Saved(Pad, intact: true) };
            Assert.Equal(1, LedgerOrchestrator.EnsureUninstallGapTakeover(false));
            Assert.Null(Ledger.OpenGapTakeover);

            Ledger.ResetForTesting();
            Assert.Equal(0, TakeOver(new GameAction[0]));
            Assert.Null(Ledger.OpenGapTakeover);
        }

        // Stock's ProtoDestructible.GetDamage order: a registered building's flag, else the save's.
        [Fact]
        public void StockState_ARegisteredBuildingWinsOverTheSave_AndAnUnreadableOneIsLeftOut()
        {
            Dictionary<string, bool> destroyed = StockBuildingStates.ResolveDestroyed(new List<StockBuildingProbe>
            {
                Saved("saved-down", intact: false),
                Saved("saved-up", intact: true),
                new StockBuildingProbe { Id = "live-down", Registered = true, RegisteredIntact = false, SavedIntact = "True" },
                new StockBuildingProbe { Id = "live-up", Registered = true, RegisteredIntact = true, SavedIntact = "False" },
                new StockBuildingProbe { Id = "unreadable" },
            }, out string deferral);

            Assert.Null(deferral);
            Assert.Equal(new[] { "live-down", "saved-down" },
                destroyed.Where(kv => kv.Value).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray());
            Assert.Equal(4, destroyed.Count);
            Assert.Null(StockBuildingStates.ResolveDestroyed(new List<StockBuildingProbe>(), out deferral));
            Assert.NotNull(deferral);
        }

        // A building of another facility level's model is not in stock's scenario; the patch finds
        // none either.
        [Fact]
        public void ABuildingStockNoLongerHas_FilesNothing()
        {
            Assert.Equal(0, TakeOver(new[] { Row(GameActionType.FacilityDestruction, 200.0) }, Saved("SpaceCenter/Other", intact: true)));
            Assert.Null(Ledger.OpenGapTakeover);
        }
    }
}
