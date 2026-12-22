using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A tech node researched while Parsek was not installed (an uninstall gap) is named by
    /// no ledger row and sits outside every baseline captured before the gap. The cold load's
    /// current-UT recalculation patches the tech tree with a cutoff at the load clock, so its
    /// target set (the latest baseline at or before the cutoff plus the ScienceSpending rows up
    /// to it) lacks the node, and the patch used to re-lock it, taking its purchased parts. The
    /// node is now kept, while every node a ledger row names keeps today's decision.
    ///
    /// <para><c>PatchTechTree</c> cannot run headlessly (it returns on a null R&amp;D before its
    /// loop), so the cells drive the real target builder, the real named-set builder and the
    /// real branch selector <c>ResolveTechRelockOutcome</c> that the loop dispatches on, and a
    /// source cell pins that the recalculation hands the loop the whole ledger's named set.</para>
    /// </summary>
    [Collection("Sequential")]
    public class UnclaimedTechAdoptionTests : IDisposable
    {
        private const double PreGapBaselineUt = 100.0;
        private const double ReinstallLoadUt = 5000.0;

        public UnclaimedTechAdoptionTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static List<GameStateBaseline> PreGapBaseline(params string[] techIds)
        {
            var baseline = new GameStateBaseline { ut = PreGapBaselineUt };
            baseline.researchedTechIds.AddRange(techIds);
            return new List<GameStateBaseline> { baseline };
        }

        private static GameAction Research(string nodeId, double ut, bool affordable = true)
        {
            return new GameAction
            {
                Type = GameActionType.ScienceSpending,
                UT = ut,
                NodeId = nodeId,
                Cost = 45f,
                Affordable = affordable
            };
        }

        [Fact]
        public void ReinstallLoad_TargetLacksTheGapNode_WhichUsedToRelock()
        {
            // The cause, pinned: the cold load's tech cutoff is the load clock, the latest
            // baseline at or before it predates the gap, and no row names the gap node.
            var rows = new List<GameAction> { Research("basicRocketry", 50.0) };
            var target = KspStatePatcher.BuildTargetTechIdsForPatch(
                PreGapBaseline("start"), rows, ReinstallLoadUt, null, out var drops);

            Assert.Contains("start", target);
            Assert.Contains("basicRocketry", target);
            Assert.DoesNotContain("survivability", target);

            // Without the named set the branch selector re-locks it (the old behaviour).
            Assert.Equal(KspStatePatcher.TechRelockOutcome.Relock,
                KspStatePatcher.ResolveTechRelockOutcome(true, true, "survivability", drops));

            // With it, a node researched in the save and named by no row is kept.
            var named = KspStatePatcher.BuildLedgerNamedTechIds(rows);
            Assert.Equal(KspStatePatcher.TechRelockOutcome.KeptUnclaimed,
                KspStatePatcher.ResolveTechRelockOutcome(true, true, "survivability", drops, named));
        }

        [Fact]
        public void RewindPastARow_StillRelocks_AnyRowStateNamesTheNode()
        {
            // The committed timeline researches advRocketry at UT 300; a rewind to UT 200
            // must still take it back, whatever state the row is in.
            var future = Research("advRocketry", 300.0);
            var notCounted = Research("generalRocketry", 400.0, affordable: false);
            var rows = new List<GameAction> { future, notCounted };
            var target = KspStatePatcher.BuildTargetTechIdsForPatch(
                PreGapBaseline("start"), rows, 200.0, null, out var drops);
            var named = KspStatePatcher.BuildLedgerNamedTechIds(rows);

            Assert.DoesNotContain("advRocketry", target);
            Assert.Equal(KspStatePatcher.TechRelockOutcome.Relock,
                KspStatePatcher.ResolveTechRelockOutcome(true, true, "advRocketry", drops, named));
            Assert.Equal(KspStatePatcher.TechRelockOutcome.Relock,
                KspStatePatcher.ResolveTechRelockOutcome(true, true, "generalRocketry", drops, named));
        }

        [Fact]
        public void TombstonedRow_StillRelocks()
        {
            // A merge tombstone retires the row and excludes the node from the baseline, but
            // the row stays in the ledger, so the node is named and the re-lock stands.
            var retired = Research("advRocketry", 150.0);
            var target = KspStatePatcher.BuildTargetTechIdsForPatch(
                PreGapBaseline("start", "advRocketry"), new List<GameAction>(), 200.0,
                new[] { "advRocketry" }, out var drops);
            var named = KspStatePatcher.BuildLedgerNamedTechIds(new List<GameAction> { retired });

            Assert.DoesNotContain("advRocketry", target);
            Assert.Equal(KspStatePatcher.TechRelockOutcome.Relock,
                KspStatePatcher.ResolveTechRelockOutcome(true, true, "advRocketry", drops, named));
        }

        [Fact]
        public void StaticOnlyAvailable_WithNoProtoNode_IsStillNormalized()
        {
            // Only the static tree half says Available: nothing was researched in the save
            // (no proto node, no parts), so the stale static state is still dropped.
            var named = KspStatePatcher.BuildLedgerNamedTechIds(null);
            Assert.Empty(named);
            Assert.Equal(KspStatePatcher.TechRelockOutcome.Relock,
                KspStatePatcher.ResolveTechRelockOutcome(true, false, "survivability", null, named));
            Assert.Equal(KspStatePatcher.TechRelockOutcome.AlreadyUnavailable,
                KspStatePatcher.ResolveTechRelockOutcome(false, false, "survivability", null, named));
        }

        [Fact]
        public void UnaffordableGuard_StillWinsForANamedNode()
        {
            var refused = Research("advRocketry", 100.0, affordable: false);
            refused.UnaffordableRunningScience = 10.0;
            var rows = new List<GameAction> { refused };
            var target = KspStatePatcher.BuildTargetTechIdsForPatch(
                PreGapBaseline("start"), rows, 200.0, null, out var drops);
            var named = KspStatePatcher.BuildLedgerNamedTechIds(rows);

            Assert.DoesNotContain("advRocketry", target);
            Assert.Equal(KspStatePatcher.TechRelockOutcome.RefusedUnaffordable,
                KspStatePatcher.ResolveTechRelockOutcome(true, true, "advRocketry", drops, named));
        }

        [Fact]
        public void BuildLedgerNamedTechIds_ReadsOnlyScienceSpendingNodeIds()
        {
            var rows = new List<GameAction>
            {
                Research("a", 1.0),
                Research("b", 2.0, affordable: false),
                new GameAction { Type = GameActionType.ScienceEarning, SubjectId = "c", NodeId = "c" },
                new GameAction { Type = GameActionType.ScienceSpending, NodeId = "" },
                null
            };
            var named = KspStatePatcher.BuildLedgerNamedTechIds(rows);
            Assert.Equal(2, named.Count);
            Assert.Contains("a", named);
            Assert.Contains("b", named);
        }

        [Fact]
        public void Recalculation_HandsTheWholeLedgersNamedSetToThePatch()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string recalc = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "GameActions", "LedgerOrchestrator.Recalculate.cs")));
            string patcher = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "GameActions", "KspStatePatcher.cs")));
            string tech = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "GameActions", "KspStatePatcher.Tech.cs")));

            Assert.Contains("ledgerNamedTechIds = KspStatePatcher.BuildLedgerNamedTechIds(Ledger.Actions);", recalc);
            Assert.Contains("ledgerNamedTechIds: ledgerNamedTechIds", recalc);
            Assert.Contains("committedTechUnlockIds, committedTechUnlockLiveUt, ledgerNamedTechIds);", patcher);
            Assert.Contains("PatchTechTree(targetTechIds, techUtCutoff, techBaselineUt, unaffordableTechDrops,\n                ledgerNamedTechIds);",
                patcher.Replace("\r\n", "\n"));
            Assert.Contains("currentlyAvailable, protoBackedAvailable, techId, unaffordableDrops,\n                        ledgerNamedTechIds);",
                tech.Replace("\r\n", "\n"));
        }
    }
}
