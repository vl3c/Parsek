using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// KSC-REPAIR-AFTER-REWIND-DOUBLE-CHARGE, narrowed to nothing by the owner rulings of
    /// 2026-12-06: a committed repair that covers a destroyed building's destruction no
    /// longer holds the facility's Repair, paid or free (the repair is left to the walk's
    /// intact rule, <c>FacilityRepairEarlierThanCommittedTests</c>); it still holds the
    /// Upgrade and the Rebuild. The covering rule those read, the Repair button's note and
    /// allow lines, the replay bypass and the stock members.
    /// </summary>
    [Collection("Sequential")]
    public class FacilityRepairBlockTests : IDisposable
    {
        private const string LaunchPadId = "SpaceCenter/LaunchPad";
        private const string PadBuilding = "SpaceCenter/LaunchPad/Facility/LaunchPadMedium/ksp_pad_launchPad";
        private const string PadTower = "SpaceCenter/LaunchPad/Facility/LaunchPadMedium/ksp_pad_waterTower";
        private const string VabId = "SpaceCenter/VehicleAssemblyBuilding";
        private const string VabBuilding = "SpaceCenter/VehicleAssemblyBuilding/Facility/mainBuilding";

        private readonly List<string> logLines = new List<string>();
        private readonly List<(string title, string reason)> dialogs = new List<(string, string)>();

        private static readonly Func<double, string> Fmt =
            ut => "D" + ((long)(ut / 100.0)).ToString(CultureInfo.InvariantCulture);

        public FacilityRepairBlockTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            StockUiFacilityDecoration.ResetForTesting();
            FacilityDisplayNames.FacilityNameLookupForTesting = id => null;
            CommittedActionDialog.TestHookForTesting = (title, reason, detail) => dialogs.Add((title, reason));
        }

        public void Dispose()
        {
            CommittedActionDialog.TestHookForTesting = null;
            FacilityDisplayNames.FacilityNameLookupForTesting = null;
            GameStateRecorder.IsReplayingActions = false;
            StockUiFacilityDecoration.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static GameAction Destroy(double ut, string buildingId) =>
            new GameAction { UT = ut, Type = GameActionType.FacilityDestruction, FacilityId = buildingId };

        private static GameAction Repair(double ut, string buildingId, float cost = 0f) =>
            new GameAction { UT = ut, Type = GameActionType.FacilityRepair, FacilityId = buildingId, FacilityCost = cost };

        private static FacilityRepairCapture.BuildingRepairInput B(string id, bool destroyed) =>
            new FacilityRepairCapture.BuildingRepairInput { BuildingId = id, IsDestroyed = destroyed, RepairCost = 4000f };

        private static List<FacilityRepairCapture.BuildingRepairInput> Pad(bool padDestroyed, bool towerDestroyed = false) =>
            new List<FacilityRepairCapture.BuildingRepairInput> { B(PadBuilding, padDestroyed), B(PadTower, towerDestroyed) };

        private static bool Covered(CommittedFutureIndex index, IEnumerable<FacilityRepairCapture.BuildingRepairInput> b, double now) =>
            StockUiReservationPredicates.CommittedRepairsCoveringFacility(index, b, now).Count > 0;

        // ---------------- index ----------------

        [Fact]
        public void Index_ClassifiesDestructionAndRepairRowsByBuildingId_AndCountsThem()
        {
            CommittedFutureKind kind;
            string key;
            Assert.True(CommittedFutureIndex.TryClassify(Repair(10, PadBuilding), out kind, out key));
            Assert.Equal(CommittedFutureKind.FacilityRepair, kind);
            Assert.Equal(PadBuilding, key);
            Assert.True(CommittedFutureIndex.TryClassify(Destroy(10, PadBuilding), out kind, out key));
            Assert.Equal(CommittedFutureKind.FacilityDestruction, kind);
            Assert.False(CommittedFutureIndex.TryClassify(Repair(10, null), out kind, out key));

            Ledger.AddAction(Destroy(100, PadBuilding));
            Ledger.AddAction(Repair(1000, PadBuilding, 4000f));
            var index = CommittedFutureIndexCache.Current;
            Assert.Equal(4000f, index.FirstFuture(CommittedFutureKind.FacilityRepair, PadBuilding, 500).Amount);
            Assert.Contains("destroy=1 repair=1 ", index.DescribeCounts());
        }

        // ---------------- the covering rule (Upgrade and Rebuild still read it) ----------------

        [Theory]
        [InlineData(500.0, true)]
        [InlineData(1000.0, false)]
        [InlineData(5000.0, false)]
        public void Covered_ADestroyedBuilding_UntilTheCommittedRepair(double now, bool covered)
        {
            Ledger.AddAction(Destroy(100, PadBuilding));
            Ledger.AddAction(Repair(1000, PadBuilding));
            Assert.Equal(covered, Covered(CommittedFutureIndexCache.Current, Pad(true), now));
        }

        [Fact]
        public void NotCovered_AnotherBuilding_AnIntactBuilding_NoRows_OrNoBuildings()
        {
            Ledger.AddAction(Destroy(100, PadBuilding));
            Ledger.AddAction(Repair(1000, PadBuilding));
            var index = CommittedFutureIndexCache.Current;

            // Another facility's destroyed building.
            Assert.False(Covered(index, new[] { B(VabBuilding, true) }, 500));
            // The same facility, but only the tower (no committed repair) is destroyed.
            Assert.False(Covered(index, Pad(false, true), 500));
            // The covered building is intact now (stock's Repair would not touch it).
            Assert.False(Covered(index, Pad(false), 500));
            Assert.False(Covered(index, null, 500));
            Assert.False(Covered(null, Pad(true), 500));
        }

        [Fact]
        public void NotCovered_WhenACommittedDestructionComesFirst_TheLiveDestructionIsANewOne()
        {
            // Rewound to before the committed destruction; the player destroyed the pad live.
            Ledger.AddAction(Destroy(300, PadBuilding));
            Ledger.AddAction(Repair(1000, PadBuilding));
            var index = CommittedFutureIndexCache.Current;
            Assert.False(Covered(index, Pad(true), 200));
            Assert.Null(StockUiReservationPredicates.CommittedRepairCoveringDestruction(index, PadBuilding, 200));
            // Past the committed destruction, the committed repair covers it again.
            Assert.True(Covered(index, Pad(true), 400));
            // A destruction and a repair at the same UT do not cover a destruction before them.
            Ledger.AddAction(Destroy(2000, PadBuilding));
            Ledger.AddAction(Repair(2000, PadBuilding));
            CommittedFutureIndexCache.Invalidate("test");
            Assert.Null(StockUiReservationPredicates.CommittedRepairCoveringDestruction(
                CommittedFutureIndexCache.Current, PadBuilding, 1500));
        }

        // catches: a repair the walk does not charge (a repair after a repair) dropping out of
        // the index. It covers only while stock shows the building destroyed and the walk has
        // it intact, i.e. a destruction no ledger row carries yet (a flight not committed).
        [Fact]
        public void AnUnchargedRepairAfterARepair_CoversOnlyAnUnledgeredDestruction()
        {
            Ledger.AddAction(Destroy(50, PadBuilding));
            Ledger.AddAction(Repair(100, PadBuilding));
            Ledger.AddAction(Repair(400, PadBuilding));
            var index = CommittedFutureIndexCache.Current;

            Assert.False(Covered(index, Pad(false), 200));
            Assert.True(Covered(index, Pad(true), 200));
            Assert.Equal(400.0,
                StockUiReservationPredicates.CommittedRepairCoveringDestruction(index, PadBuilding, 200).UT);
            Assert.False(Covered(index, Pad(true), 400));
        }

        [Fact]
        public void TwoBuildingsRepairedOnDifferentDates_CoverBuildingByBuilding()
        {
            Ledger.AddAction(Destroy(100, PadBuilding));
            Ledger.AddAction(Destroy(100, PadTower));
            Ledger.AddAction(Repair(1000, PadBuilding));
            Ledger.AddAction(Repair(2000, PadTower));
            var index = CommittedFutureIndexCache.Current;

            var both = StockUiReservationPredicates.CommittedRepairsCoveringFacility(index, Pad(true, true), 500);
            Assert.Equal(new[] { 1000.0, 2000.0 }, both.Select(e => e.UT).ToArray());
            // The pad is repaired by the walk at 1000; the tower is still covered.
            var tower = StockUiReservationPredicates.CommittedRepairsCoveringFacility(index, Pad(false, true), 1500);
            Assert.Equal(2000.0, tower.Single().UT);
        }

        // ---------------- menu decoration: never marked, never refused ----------------

        // catches: a free covering repair still greying Repair (owner ruling 2026-12-06 23:32:
        // paying earlier for what the timeline gets free is the player's choice).
        [Theory]
        [InlineData(0f)]
        [InlineData(4000f)]
        public void ForFacilityMenuRepair_NeverMarksOrBlocks_ACoveredRepairCarriesTheNote(float cost)
        {
            Ledger.AddAction(Destroy(100, PadBuilding));
            Ledger.AddAction(Repair(1000, PadBuilding, cost));
            var index = CommittedFutureIndexCache.Current;

            var d = StockUiDecorationQuery.ForFacilityMenuRepair(index, 500, LaunchPadId, Pad(true), false, Fmt);
            Assert.Equal(StockUiScreen.FacilityMenu, d.Screen);
            Assert.Equal(StockUiDecorationQuery.FacilityMenuRepairTab, d.Tab);
            Assert.Equal(StockUiDecorationKind.None, d.Kind);
            Assert.Equal(LaunchPadId, d.Id);
            Assert.False(d.Marked);
            Assert.False(d.Blocked);
            Assert.False(StockUiFacilityDecoration.Decide(d).DisableUpgrade);
            Assert.Equal(cost > 0f
                    ? "Repaired on D10 on timeline. You can repair earlier: the later repair is then not charged."
                    : "Repaired on D10 on timeline at no cost. You can repair earlier, but you pay for it now.",
                d.Note);

            var replay = StockUiDecorationQuery.ForFacilityMenuRepair(index, 500, LaunchPadId, Pad(true), true, Fmt);
            Assert.False(replay.Marked || replay.Blocked);
            Assert.Null(replay.Note);
            var after = StockUiDecorationQuery.ForFacilityMenuRepair(index, 1000, LaunchPadId, Pad(true), false, Fmt);
            Assert.False(after.Blocked);
            Assert.Null(after.Note);
        }

        [Fact]
        public void LogFacilityMenuRepair_TheNoteIsItsOwnLine_UnmarkedSaysWhy()
        {
            Ledger.AddAction(Destroy(100, PadBuilding));
            Ledger.AddAction(Repair(1000, PadBuilding));
            var index = CommittedFutureIndexCache.Current;

            var d = StockUiDecorationQuery.ForFacilityMenuRepair(index, 500, LaunchPadId, Pad(true), false, Fmt);
            StockUiDecorationQuery.LogFacilityMenuRepair(d, false, true, "values modified");
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][StockUiOverlay]")
                && l.Contains("note screen=FacilityMenu tab=Repair item=SpaceCenter/LaunchPad note=\"Repaired on D10 on timeline at no cost."));
            Assert.Contains(logLines, l => l.Contains(
                "FacilityMenu SpaceCenter/LaunchPad Repair left to stock (values modified): every covering committed future repair is left to the walk's intact rule (allowed earlier)"));

            StockUiDecorationQuery.LogFacilityMenuRepair(
                StockUiDecorationQuery.ForFacilityMenuRepair(index, 500, VabId, new[] { B(VabBuilding, false) }, false, Fmt),
                false, false, "values modified");
            StockUiDecorationQuery.LogFacilityMenuRepair(
                StockUiDecorationQuery.ForFacilityMenuRepair(index, 500, LaunchPadId, Pad(false, true), false, Fmt),
                false, true, "values modified");
            StockUiDecorationQuery.LogFacilityMenuRepair(
                StockUiDecorationQuery.ForFacilityMenuRepair(index, 500, LaunchPadId, Pad(true), true, Fmt),
                true, true, "timeline changed");
            Assert.Contains(logLines, l => l.Contains(
                "FacilityMenu SpaceCenter/VehicleAssemblyBuilding Repair left to stock (values modified): no destroyed building"));
            Assert.Contains(logLines, l => l.Contains(
                "FacilityMenu SpaceCenter/LaunchPad Repair left to stock (values modified): no committed future repair covers the destruction"));
            Assert.Contains(logLines, l => l.Contains(
                "Repair left to stock (timeline changed): action replay in progress"));
            // No Repair line is a `decorate` line: the GUI mirror never reads one as a mark.
            Assert.DoesNotContain(logLines, l => l.Contains("decorate ") && l.Contains("tab=Repair"));
        }

        // ---------------- the allow line ----------------

        [Fact]
        public void AllowLine_NamesTheFirstCoveringRepair_WithLaterRowFree_AndNeverShowsADialog()
        {
            Ledger.AddAction(Destroy(100, PadBuilding));
            Ledger.AddAction(Repair(1000, PadBuilding));
            Ledger.AddAction(Destroy(100, VabBuilding));
            Ledger.AddAction(Repair(2000, VabBuilding, 3000f));
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 500;

            FacilityRepairBlock.LogRepairAllowedForBuildings(LaunchPadId, Pad(true));
            FacilityRepairBlock.LogRepairAllowedForBuildings(VabId,
                new List<FacilityRepairCapture.BuildingRepairInput> { B(VabBuilding, true) });
            FacilityRepairBlock.LogRepairAllowedForBuildings(LaunchPadId, Pad(false, true));

            Assert.Empty(dialogs);
            Assert.DoesNotContain(logLines, l => l.Contains("Blocking facility repair"));
            Assert.Contains(logLines, l => l.Contains("[INFO][FacilityRepairPatch]")
                && l.Contains("Allowing facility repair: 'SpaceCenter/LaunchPad' - destroyedBuildings=1, "
                    + "1 committed future repair(s) left to the intact rule, first building='" + PadBuilding + "' ut=1000 cost=0: ")
                && l.Contains("laterRowFree=true") && l.Contains("nowUT=500"));
            Assert.Contains(logLines, l => l.Contains("[INFO][FacilityRepairPatch]")
                && l.Contains("Allowing facility repair: 'SpaceCenter/VehicleAssemblyBuilding' - destroyedBuildings=1, 1 committed")
                && l.Contains("cost=3000: ") && l.Contains("laterRowFree=false"));
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][FacilityRepairPatch]")
                && l.Contains("Allowing facility repair: 'SpaceCenter/LaunchPad' - destroyedBuildings=1, "
                    + "no committed future repair covers the destruction"));
        }

        [Fact]
        public void AllowLine_DuringReplay_SaysSo()
        {
            Ledger.AddAction(Destroy(100, PadBuilding));
            Ledger.AddAction(Repair(1000, PadBuilding));
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 500;
            GameStateRecorder.IsReplayingActions = true;

            Assert.False(StockUiDecorationQuery.ForFacilityMenuRepair(
                CommittedFutureIndexCache.Current, 500, LaunchPadId, Pad(true), true, Fmt).Blocked);
            FacilityRepairBlock.LogRepairAllowedForBuildings(LaunchPadId, Pad(true));
            Assert.Empty(dialogs);
            Assert.Contains(logLines, l => l.Contains("[FacilityRepairPatch]") && l.Contains("action replay in progress"));
        }

        // ---------------- stock members ----------------

        [Fact]
        public void Target_RepairButton_IsTheProtectedButtonField_AndItsFieldRefResolves()
        {
            var field = AccessTools.Field(typeof(KSCFacilityContextMenu), StockUiFacilityDecoration.RepairButtonFieldName);
            Assert.NotNull(field);
            Assert.True(field.IsFamily, "stock declares RepairButton protected");
            Assert.Equal("UnityEngine.UI.Button", field.FieldType.FullName);
            // The test project does not reference UnityEngine.UI, so the accessor is invoked by name.
            var resolve = typeof(StockUiFacilityDecoration).GetMethod("ResolveRepairButtonRefForTesting",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(resolve);
            Assert.NotNull(resolve.Invoke(null, null));
        }

        [Fact]
        public void Target_TheRepairFacilityPrefix_CanSkipTheOriginal()
        {
            var prefix = typeof(FacilityRepairScopePatch).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(prefix);
            Assert.Equal(typeof(bool), prefix.ReturnType);
            Assert.NotNull(typeof(SpaceCenterBuilding).GetMethod("RepairFacility",
                BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(bool) }, null));
            Assert.NotNull(typeof(DestructibleBuilding).GetProperty("IsDestroyed"));
            Assert.NotNull(typeof(DestructibleBuilding).GetField("id"));
        }

        [Fact]
        public void BlockedDialogTitle_NamesTheFacility_FromAFacilityOrABuildingId()
        {
            Assert.Equal("Cannot repair \"Launch Pad\"", FacilityRepairBlock.BlockedDialogTitle(LaunchPadId));
            Assert.Equal("Cannot repair \"Launch Pad\"", FacilityRepairBlock.BlockedDialogTitle(PadBuilding));
        }
    }
}
