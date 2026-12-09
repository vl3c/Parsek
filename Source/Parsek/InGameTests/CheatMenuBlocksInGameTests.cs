using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using Parsek.Patches;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The stock Alt+F12 cheat menu and debug console against Parsek, driven through the REAL
    /// stock entry points (owner rulings 2026-12-07). xUnit proves each decision headless; these
    /// cells prove the pieces only live KSP has: every cheat patch binds to its stock target,
    /// a cheat change of funds, science or reputation made through stock's own Add and Set
    /// methods files exactly one live-only row at the amount stock applied and leaves the next
    /// recalculation nothing to adjust, the Hack Gravity widget's own methods leave every body's
    /// gravity alone, Regenerate contracts reads the live committed-future index, and a
    /// Rendezvous with a ghost map vessel leaves the active vessel where it is.
    ///
    /// <para>SAFETY: a SPACECENTER batch restores <c>persistent.sfs</c> on disk only, so each
    /// cell undoes its in-memory changes: the pools end where they started (the cycle's last
    /// Set puts them back; a failed cycle restores them under the resource suppression), the
    /// rows the cycle filed and the changed events it captured are removed, and the stock pool
    /// reference is put back from a snapshot. Every recalculation inside a cycle sends its
    /// adjustment rows to <see cref="KspStatePatcher.StockPoolAdjustmentSinkForTesting"/>, never
    /// the ledger. The Hack Gravity cell restores every body's <c>GeeASL</c> and the widget's
    /// fields; Regenerate and the Rendezvous call no stock code that could change the save
    /// unless the patch is bound and refuses it.</para>
    /// </summary>
    public class CheatMenuBlocksInGameTests
    {
        private const string Category = "CheatMenuBlocks";
        private const string Tag = "CheatMenuBlocksTest";
        private const string ParsekHarmonyId = "com.parsek.mod";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------------------------
        // Patch binding
        // ------------------------------------------------------------------------------

        private struct PatchExpectation
        {
            public string Label;
            public MethodBase Target;
            public Type PatchClass;

            public PatchExpectation(string label, MethodBase target, Type patchClass)
            {
                Label = label;
                Target = target;
                PatchClass = patchClass;
            }
        }

        private static List<PatchExpectation> CheatPatchExpectations()
        {
            var list = new List<PatchExpectation>
            {
                new PatchExpectation("ConsoleCommands.OnSwitchCommand (/switch)",
                    AccessTools.Method(typeof(ConsoleCommands), "OnSwitchCommand", new[] { typeof(string) }),
                    typeof(ConsoleSwitchCommandPatch)),
                new PatchExpectation("FlightGlobals.SetShipOrbitRendezvous (Rendezvous)",
                    AccessTools.Method(typeof(FlightGlobals), nameof(FlightGlobals.SetShipOrbitRendezvous)),
                    typeof(CheatRendezvousTargetPatch)),
                new PatchExpectation("CheatsComets.OnKillClick (Comets Kill)",
                    AccessTools.Method(typeof(CheatsComets), "OnKillClick", Type.EmptyTypes),
                    typeof(CheatCometKillPatch)),
                new PatchExpectation("HackGravity.SetGravityFactor",
                    AccessTools.Method(typeof(HackGravity), "SetGravityFactor", new[] { typeof(double) }),
                    typeof(HackGravityPatch)),
                new PatchExpectation("HackGravity.OnToggleChanged",
                    AccessTools.Method(typeof(HackGravity), "OnToggleChanged", new[] { typeof(bool) }),
                    typeof(HackGravityTogglePatch)),
                new PatchExpectation("HackGravity.OnSliderChanged",
                    AccessTools.Method(typeof(HackGravity), "OnSliderChanged", new[] { typeof(float) }),
                    typeof(HackGravitySliderPatch)),
                new PatchExpectation("ContractSystem.RebuildContracts (Regenerate)",
                    ContractSystemRebuildContractsScopePatch.ResolveTargetMethodForTesting(),
                    typeof(ContractSystemRebuildContractsScopePatch)),
                new PatchExpectation("Contract.Cancel",
                    ContractCancelPatch.ResolveTargetMethodForTesting(),
                    typeof(ContractCancelPatch)),
                new PatchExpectation("Contract.Complete (debug complete)",
                    ContractDebugCompletePatch.ResolveTargetMethodForTesting(),
                    typeof(ContractDebugCompletePatch)),
                new PatchExpectation("ScreenKerbalCreate.OnSubmitClicked (Create kerbal)",
                    KerbalCreateCapturePatch.ResolveTargetMethodForTesting(),
                    typeof(KerbalCreateCapturePatch)),
                new PatchExpectation("FlightGlobals.PostOrbitSet (Set Orbit teleport)",
                    AccessTools.Method(typeof(FlightGlobals), "PostOrbitSet"),
                    typeof(CheatTeleportPatch)),
            };
            List<MethodBase> callers = ContractDebugCompleteCallerScopePatch.ResolveTargetMethodsForTesting();
            for (int i = 0; i < callers.Count; i++)
                list.Add(new PatchExpectation(
                    callers[i].DeclaringType.Name + "." + callers[i].Name + " (debug contract complete caller)",
                    callers[i], typeof(ContractDebugCompleteCallerScopePatch)));
            if (callers.Count < 2)
                list.Add(new PatchExpectation("debug contract complete caller (missing)", null,
                    typeof(ContractDebugCompleteCallerScopePatch)));
            return list;
        }

        /// <summary>True when Parsek's Harmony instance put a patch method of
        /// <paramref name="patchClass"/> on <paramref name="target"/>.</summary>
        private static bool IsBoundBy(MethodBase target, Type patchClass, out string detail)
        {
            detail = null;
            if (target == null)
            {
                detail = "stock target did not resolve";
                return false;
            }
            HarmonyLib.Patches info = Harmony.GetPatchInfo(target);
            if (info == null)
            {
                detail = "no Harmony patch on the target";
                return false;
            }
            IEnumerable<Patch> all = info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers)
                .Concat(info.Transpilers);
            foreach (Patch p in all)
            {
                if (p != null && p.owner == ParsekHarmonyId && p.PatchMethod != null
                    && p.PatchMethod.DeclaringType == patchClass)
                    return true;
            }
            detail = "owners=[" + string.Join(",", info.Owners != null ? info.Owners.ToArray() : new string[0]) + "] but no "
                + patchClass.Name + " method";
            return false;
        }

        [InGameTest(Category = Category,
            Description = "Every cheat-menu patch (console /switch, Rendezvous, Comets Kill, Hack Gravity's three methods, Regenerate contracts, Contract Cancel and Complete, the two debug contract-complete callers, Create kerbal, the Set Orbit teleport) is bound by Parsek's Harmony instance to its real stock target on this KSP build.")]
        public void EveryCheatPatchBindsToItsStockTarget()
        {
            List<PatchExpectation> expected = CheatPatchExpectations();
            var unbound = new List<string>();
            for (int i = 0; i < expected.Count; i++)
            {
                if (!IsBoundBy(expected[i].Target, expected[i].PatchClass, out string detail))
                    unbound.Add(expected[i].Label + ": " + detail);
            }
            ParsekLog.Info(Tag, "Cheat patch binding: bound=" + (expected.Count - unbound.Count).ToString(IC)
                + "/" + expected.Count.ToString(IC)
                + (unbound.Count > 0 ? " unbound=[" + string.Join("; ", unbound.ToArray()) + "]" : ""));
            InGameAssert.AreEqual(0, unbound.Count,
                "Every cheat patch must bind to its stock target; unbound: " + string.Join("; ", unbound.ToArray()));
        }

        // ------------------------------------------------------------------------------
        // Currency cheats: one live-only row per change, nothing left to adjust
        // ------------------------------------------------------------------------------

        private sealed class PoolCycle
        {
            public StockPool Pool;
            public string Name;
            public GameStateEventType ChangedEvent;
            public Func<double> Read;
            public Action<double> AddCheat;
            public Action<double> SetCheat;
            public Action<double> RestoreSilently;
            public double Gain;
            public double SetOffset;
            public double Tolerance;
            public GameActionType GainType;
            public GameActionType LossType;
        }

        /// <summary>The signed pool change a live-only cheat row carries (positive = gain).</summary>
        private static double SignedCheatAmount(GameAction row)
        {
            switch (row.Type)
            {
                case GameActionType.FundsEarning: return row.FundsAwarded;
                case GameActionType.FundsSpending: return -row.FundsSpent;
                case GameActionType.ScienceLabEarning: return row.ScienceAwarded;
                case GameActionType.ScienceSpending: return -row.Cost;
                case GameActionType.ReputationEarning: return row.NominalRep;
                case GameActionType.ReputationPenalty: return -row.NominalPenalty;
                default: return double.NaN;
            }
        }

        private static List<GameStateEvent> CheatEventsOf(GameStateEventType type)
        {
            string key = TransactionReasons.Cheating.ToString();
            return GameStateStore.Events.Where(e => e.eventType == type && e.key == key).ToList();
        }

        private static int CountAdjustments(List<GameAction> sink, StockPool pool)
        {
            return sink.Count(a => a != null && a.Type == GameActionType.StockPoolAdjustment && a.AdjustmentPool == pool);
        }

        /// <summary>
        /// The shared cycle: Add +gain, Add -gain (the Alt+F12 buttons' path), Set to start +
        /// offset and Set back to start (the debug console's path), all under stock's
        /// <c>Cheating</c> reason. Each change must file exactly one untagged live-only row
        /// under <c>Cheating</c> whose signed amount is the change stock applied, and a full
        /// recalculation after it must file no stock pool adjustment and keep the pool where
        /// the cheat put it.
        /// </summary>
        private static IEnumerator RunPoolCycle(PoolCycle c)
        {
            if (!LedgerOrchestrator.IsInitialized)
            {
                InGameAssert.Skip("the ledger orchestrator is not initialized in this scene");
                yield break;
            }
            if (GameStateRecorder.SuppressResourceEvents || GameStateRecorder.IsReplayingActions)
            {
                InGameAssert.Skip("resource event capture is suppressed right now (a replay or restore is running)");
                yield break;
            }

            double start = c.Read();
            var referenceSnapshot = new ConfigNode("STOCK_POOL_REFERENCE_SNAPSHOT");
            StockPoolReference.SaveTo(referenceSnapshot);
            List<GameStateEvent> eventsBefore = CheatEventsOf(c.ChangedEvent);
            var filed = new List<GameAction>();
            var sink = new List<GameAction>();
            Action<GameAction> priorSink = KspStatePatcher.StockPoolAdjustmentSinkForTesting;
            KspStatePatcher.StockPoolAdjustmentSinkForTesting = sink.Add;
            string cleanupNote = null;
            bool settled = false;
            try
            {
                // Settle: a recalculation before any cheat must itself have nothing to adjust,
                // or a cheat's own adjustment could not be told from the pool's earlier drift.
                LedgerOrchestrator.RecalculateAndPatch();
                if (CountAdjustments(sink, c.Pool) > 0)
                {
                    InGameAssert.Skip($"the {c.Name} pool already disagrees with the ledger before any cheat " +
                        $"({CountAdjustments(sink, c.Pool)} adjustment row(s) on the settle recalculation), so a cheat's own " +
                        "adjustment cannot be isolated on this host");
                    yield break;
                }
                sink.Clear();
                start = c.Read();
                settled = true;

                var steps = new List<KeyValuePair<string, Action>>
                {
                    new KeyValuePair<string, Action>("Add +" + c.Gain.ToString("R", IC), () => c.AddCheat(c.Gain)),
                    new KeyValuePair<string, Action>("Add -" + c.Gain.ToString("R", IC), () => c.AddCheat(-c.Gain)),
                    new KeyValuePair<string, Action>("Set " + (start + c.SetOffset).ToString("R", IC),
                        () => c.SetCheat(start + c.SetOffset)),
                    new KeyValuePair<string, Action>("Set " + start.ToString("R", IC), () => c.SetCheat(start)),
                };

                var amounts = new List<string>();
                for (int s = 0; s < steps.Count; s++)
                {
                    string label = c.Name + " " + steps[s].Key;
                    var known = new HashSet<string>(Ledger.Actions.Where(a => a != null).Select(a => a.ActionId),
                        StringComparer.Ordinal);
                    double before = c.Read();
                    steps[s].Value();
                    double after = c.Read();
                    double applied = after - before;
                    InGameAssert.IsTrue(Math.Abs(applied) > c.Tolerance,
                        $"{label}: stock must have changed the pool (before={before.ToString("R", IC)} after={after.ToString("R", IC)})");

                    List<GameAction> fresh = Ledger.Actions
                        .Where(a => a != null && !known.Contains(a.ActionId)).ToList();
                    filed.AddRange(fresh);
                    InGameAssert.AreEqual(1, fresh.Count,
                        $"{label}: exactly one ledger row must be filed for the change; filed=[" +
                        string.Join(", ", fresh.Select(a => a.Type + "/" + (a.IncomeReason ?? "-")).ToArray()) + "]");
                    GameAction row = fresh[0];
                    InGameAssert.AreEqual(TransactionReasons.Cheating.ToString(), row.IncomeReason,
                        $"{label}: the row must be live-only under Cheating");
                    InGameAssert.IsTrue(string.IsNullOrEmpty(row.RecordingId),
                        $"{label}: the row must be untagged (recordingId='{row.RecordingId}')");
                    InGameAssert.AreEqual(applied > 0 ? c.GainType : c.LossType, row.Type,
                        $"{label}: the row kind must match the direction of the change");
                    double signed = SignedCheatAmount(row);
                    InGameAssert.ApproxEqual(applied, signed, c.Tolerance,
                        $"{label}: the row must carry the amount stock applied");
                    amounts.Add(signed.ToString("+0.###;-0.###", IC));

                    // The income door recalculates one frame later; then a full recalculation.
                    yield return null;
                    yield return null;
                    LedgerOrchestrator.RecalculateAndPatch();
                    int adjustments = CountAdjustments(sink, c.Pool);
                    InGameAssert.AreEqual(0, adjustments,
                        $"{label}: the recalculation after a filed cheat change must file no {c.Name} StockPoolAdjustment");
                    InGameAssert.ApproxEqual(after, c.Read(), c.Tolerance,
                        $"{label}: the recalculation must keep the pool where the cheat put it");
                }

                InGameAssert.ApproxEqual(start, c.Read(), c.Tolerance,
                    $"{c.Name}: the cycle must end at the starting value");
                ParsekLog.Info(Tag,
                    $"Cheat {c.Name} cycle: rows={filed.Count.ToString(IC)} amounts=[{string.Join(" ", amounts.ToArray())}] " +
                    $"reason=Cheating adjustments=0 end={c.Read().ToString("R", IC)}");
            }
            finally
            {
                try
                {
                    if (Math.Abs(c.Read() - start) > c.Tolerance)
                    {
                        using (SuppressionGuard.Resources())
                            c.RestoreSilently(start);
                    }
                    var ids = new HashSet<string>(filed.Select(a => a.ActionId), StringComparer.Ordinal);
                    List<GameAction> removed = ids.Count > 0
                        ? Ledger.RemoveWhere(a => a != null && ids.Contains(a.ActionId), "cheat-menu-blocks-cleanup")
                        : new List<GameAction>();
                    int eventsRemoved = 0;
                    foreach (GameStateEvent e in CheatEventsOf(c.ChangedEvent))
                    {
                        bool wasThere = eventsBefore.Any(b => GameStateStore.EventIdentityMatches(b, e));
                        if (!wasThere && GameStateStore.RemoveEvent(e))
                            eventsRemoved++;
                    }
                    // The reference goes back BEFORE the restoring recalculation, so it measures
                    // the restored ledger against the pre-test reference (the cycle's counted rows
                    // are gone with the rows), and again after it, so nothing the test sink took
                    // stays counted.
                    StockPoolReference.LoadFrom(referenceSnapshot, "in-game-test-restore");
                    sink.Clear();
                    LedgerOrchestrator.RecalculateAndPatch();
                    int cleanupAdjustments = CountAdjustments(sink, c.Pool);
                    StockPoolReference.LoadFrom(referenceSnapshot, "in-game-test-restore");
                    cleanupNote = $"rowsRemoved={removed.Count.ToString(IC)} eventsRemoved={eventsRemoved.ToString(IC)} " +
                        $"cleanupAdjustments={cleanupAdjustments.ToString(IC)} pool={c.Read().ToString("R", IC)}";
                    if (cleanupAdjustments > 0 && settled)
                        ParsekLog.Warn(Tag, $"Cheat {c.Name} cycle cleanup: the restoring recalculation wanted to adjust " +
                            $"the pool ({cleanupNote})");
                    else
                        ParsekLog.Verbose(Tag, $"Cheat {c.Name} cycle cleanup: {cleanupNote}");
                }
                finally
                {
                    KspStatePatcher.StockPoolAdjustmentSinkForTesting = priorSink;
                }
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "Funds cheats through stock's own methods (AddFunds +/- under Cheating, the Alt+F12 buttons; SetFunds under Cheating, the debug console): each change files exactly one untagged live-only FundsEarning / FundsSpending row under Cheating at the amount stock applied, and a full recalculation after it files no StockPoolAdjustment and keeps the funds; rows, events and the pool reference are put back afterwards.")]
        public IEnumerator FundsCheatsFileOneLiveOnlyRowEach()
        {
            if (Funding.Instance == null)
            {
                InGameAssert.Skip("requires a career game with the Funding singleton");
                yield break;
            }
            yield return RunPoolCycle(new PoolCycle
            {
                Pool = StockPool.Funds,
                Name = "funds",
                ChangedEvent = GameStateEventType.FundsChanged,
                Read = () => Funding.Instance.Funds,
                AddCheat = v => Funding.Instance.AddFunds(v, TransactionReasons.Cheating),
                SetCheat = v => Funding.Instance.SetFunds(v, TransactionReasons.Cheating),
                RestoreSilently = v => Funding.Instance.SetFunds(v, TransactionReasons.None),
                Gain = 12345.0,
                SetOffset = 777.0,
                Tolerance = 0.01,
                GainType = GameActionType.FundsEarning,
                LossType = GameActionType.FundsSpending,
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "Science cheats through stock's own methods (CheatAddScience, AddScience negative under Cheating, SetScience under Cheating): each change files exactly one untagged live-only ScienceLabEarning / ScienceSpending row under Cheating at the amount stock applied, and a full recalculation after it files no StockPoolAdjustment and keeps the science; rows, events and the pool reference are put back afterwards.")]
        public IEnumerator ScienceCheatsFileOneLiveOnlyRowEach()
        {
            if (ResearchAndDevelopment.Instance == null)
            {
                InGameAssert.Skip("requires a career or science game with the R&D singleton");
                yield break;
            }
            yield return RunPoolCycle(new PoolCycle
            {
                Pool = StockPool.Science,
                Name = "science",
                ChangedEvent = GameStateEventType.ScienceChanged,
                Read = () => ResearchAndDevelopment.Instance.Science,
                AddCheat = v =>
                {
                    if (v > 0) ResearchAndDevelopment.Instance.CheatAddScience((float)v);
                    else ResearchAndDevelopment.Instance.AddScience((float)v, TransactionReasons.Cheating);
                },
                SetCheat = v => ResearchAndDevelopment.Instance.SetScience((float)v, TransactionReasons.Cheating),
                RestoreSilently = v => ResearchAndDevelopment.Instance.SetScience((float)v, TransactionReasons.None),
                Gain = 25.0,
                SetOffset = 7.5,
                Tolerance = 0.01,
                GainType = GameActionType.ScienceLabEarning,
                LossType = GameActionType.ScienceSpending,
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "Reputation cheats through stock's own methods (AddReputation +/- under Cheating, curve applied; SetReputation under Cheating): each change files exactly one untagged live-only ReputationEarning / ReputationPenalty row under Cheating at the post-curve amount stock applied, and a full recalculation after it files no StockPoolAdjustment and keeps the reputation; rows, events and the pool reference are put back afterwards.")]
        public IEnumerator ReputationCheatsFileOneLiveOnlyRowEach()
        {
            if (Reputation.Instance == null)
            {
                InGameAssert.Skip("requires a career game with the Reputation singleton");
                yield break;
            }
            yield return RunPoolCycle(new PoolCycle
            {
                Pool = StockPool.Reputation,
                Name = "reputation",
                ChangedEvent = GameStateEventType.ReputationChanged,
                Read = () => Reputation.Instance.reputation,
                AddCheat = v => Reputation.Instance.AddReputation((float)v, TransactionReasons.Cheating),
                SetCheat = v => Reputation.Instance.SetReputation((float)v, TransactionReasons.Cheating),
                RestoreSilently = v => Reputation.Instance.SetReputation((float)v, TransactionReasons.None),
                Gain = 10.0,
                SetOffset = 4.0,
                Tolerance = 0.01,
                GainType = GameActionType.ReputationEarning,
                LossType = GameActionType.ReputationPenalty,
            });
        }

        // ------------------------------------------------------------------------------
        // The Timeline's cheat row
        // ------------------------------------------------------------------------------

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A run of cheats shows as ONE pink Overview row on the Timeline (owner request 2026-12-09): stock's own AddFunds +100000, CheatAddScience +100 and AddReputation +10 under Cheating, one after the other, file three live-only rows, and the Timeline built from the live state (the window's own inputs) carries exactly one T1 Cheat row standing for all three, visible in Overview, reading \"Cheat: +100000 funds +100 sci +<rep> rep\"; pools, rows, events and the pool reference are put back afterwards.")]
        public IEnumerator CheatRunShowsAsOneTimelineRow()
        {
            if (Funding.Instance == null || ResearchAndDevelopment.Instance == null || Reputation.Instance == null)
            {
                InGameAssert.Skip("requires a career game with the Funding, R&D and Reputation singletons");
                yield break;
            }
            if (!LedgerOrchestrator.IsInitialized)
            {
                InGameAssert.Skip("the ledger orchestrator is not initialized in this scene");
                yield break;
            }
            if (GameStateRecorder.SuppressResourceEvents || GameStateRecorder.IsReplayingActions)
            {
                InGameAssert.Skip("resource event capture is suppressed right now (a replay or restore is running)");
                yield break;
            }

            var referenceSnapshot = new ConfigNode("STOCK_POOL_REFERENCE_SNAPSHOT");
            StockPoolReference.SaveTo(referenceSnapshot);
            var eventTypes = new[]
            {
                GameStateEventType.FundsChanged, GameStateEventType.ScienceChanged, GameStateEventType.ReputationChanged,
            };
            var eventsBefore = eventTypes.SelectMany(CheatEventsOf).ToList();
            var filed = new List<GameAction>();
            var sink = new List<GameAction>();
            Action<GameAction> priorSink = KspStatePatcher.StockPoolAdjustmentSinkForTesting;
            KspStatePatcher.StockPoolAdjustmentSinkForTesting = sink.Add;
            double fundsStart = Funding.Instance.Funds;
            double sciStart = ResearchAndDevelopment.Instance.Science;
            double repStart = Reputation.Instance.reputation;
            bool settled = false;
            try
            {
                LedgerOrchestrator.RecalculateAndPatch();
                if (sink.Count(a => a != null && a.Type == GameActionType.StockPoolAdjustment) > 0)
                {
                    InGameAssert.Skip("a pool already disagrees with the ledger before any cheat, so the cheat rows " +
                        "cannot be isolated on this host");
                    yield break;
                }
                sink.Clear();
                fundsStart = Funding.Instance.Funds;
                sciStart = ResearchAndDevelopment.Instance.Science;
                repStart = Reputation.Instance.reputation;
                settled = true;

                var known = new HashSet<string>(Ledger.Actions.Where(a => a != null).Select(a => a.ActionId),
                    StringComparer.Ordinal);
                Funding.Instance.AddFunds(100000.0, TransactionReasons.Cheating);
                ResearchAndDevelopment.Instance.CheatAddScience(100f);
                Reputation.Instance.AddReputation(10f, TransactionReasons.Cheating);
                filed.AddRange(Ledger.Actions.Where(a => a != null && !known.Contains(a.ActionId)));
                InGameAssert.AreEqual(3, filed.Count,
                    "three cheats must file three ledger rows; filed=[" +
                    string.Join(", ", filed.Select(a => a.Type + "/" + (a.IncomeReason ?? "-")).ToArray()) + "]");
                foreach (GameAction row in filed)
                    InGameAssert.IsTrue(TimelineEntryDisplay.IsCheatCurrencyChangeRow(row),
                        $"every filed row must be a cheat currency row ({row.Type}/{row.IncomeReason ?? "-"})");

                // The income door recalculates one frame later; then a full recalculation.
                yield return null;
                yield return null;
                LedgerOrchestrator.RecalculateAndPatch();

                List<TimelineEntry> timeline = TimelineWindowUI.BuildFromLiveState(EffectiveState.ComputeERS());
                var ids = new HashSet<string>(filed.Select(a => a.ActionId), StringComparer.Ordinal);
                List<TimelineEntry> cheatEntries = timeline.Where(e => e != null && e.CheatActions != null
                    && e.CheatActions.Any(a => a != null && ids.Contains(a.ActionId))).ToList();
                InGameAssert.AreEqual(1, cheatEntries.Count,
                    "the three cheats must show as exactly one Timeline row; rows=[" +
                    string.Join(" | ", cheatEntries.Select(e => e.DisplayText).ToArray()) + "]");
                TimelineEntry entry = cheatEntries[0];
                InGameAssert.AreEqual(TimelineEntryType.Cheat, entry.Type, "the row must be a Cheat row");
                InGameAssert.AreEqual(SignificanceTier.T1, entry.Tier, "the Cheat row must be an Overview (T1) row");
                InGameAssert.IsTrue(entry.IsCheat, "the Cheat row must be marked as a cheat (drawn pink)");
                InGameAssert.AreEqual(3, entry.CheatActions.Count(a => a != null && ids.Contains(a.ActionId)),
                    "the Cheat row must stand for all three filed rows");
                bool overview = TimelineWindowUI.IsEntryVisibleInView(
                    TimelineWindowUI.TimelineTierFilterMode.Overview, entry, false, true, true, true, null, null);
                InGameAssert.IsTrue(overview, "the Cheat row must be visible in Overview");
                InGameAssert.AreEqual(TimelineEntryDisplay.GetCheatText(filed), entry.DisplayText,
                    "the row must read the net change of each currency");
                InGameAssert.IsTrue(entry.DisplayText.StartsWith("Cheat: +100000 funds +100 sci +", StringComparison.Ordinal),
                    $"the row must read funds, then science, then reputation (text=\"{entry.DisplayText}\")");
                ParsekLog.Info(Tag,
                    $"Cheat timeline row: rows={filed.Count.ToString(IC)} entries={cheatEntries.Count.ToString(IC)} " +
                    $"type={entry.Type} tier={entry.Tier} overview={overview} text=\"{entry.DisplayText}\"");
            }
            finally
            {
                try
                {
                    using (SuppressionGuard.Resources())
                    {
                        if (Math.Abs(Funding.Instance.Funds - fundsStart) > 0.01)
                            Funding.Instance.SetFunds(fundsStart, TransactionReasons.None);
                        if (Math.Abs(ResearchAndDevelopment.Instance.Science - sciStart) > 0.01)
                            ResearchAndDevelopment.Instance.SetScience((float)sciStart, TransactionReasons.None);
                        if (Math.Abs(Reputation.Instance.reputation - repStart) > 0.01)
                            Reputation.Instance.SetReputation((float)repStart, TransactionReasons.None);
                    }
                    var ids = new HashSet<string>(filed.Select(a => a.ActionId), StringComparer.Ordinal);
                    List<GameAction> removed = ids.Count > 0
                        ? Ledger.RemoveWhere(a => a != null && ids.Contains(a.ActionId), "cheat-menu-blocks-cleanup")
                        : new List<GameAction>();
                    int eventsRemoved = 0;
                    foreach (GameStateEvent e in eventTypes.SelectMany(CheatEventsOf).ToList())
                    {
                        bool wasThere = eventsBefore.Any(b => GameStateStore.EventIdentityMatches(b, e));
                        if (!wasThere && GameStateStore.RemoveEvent(e))
                            eventsRemoved++;
                    }
                    StockPoolReference.LoadFrom(referenceSnapshot, "in-game-test-restore");
                    sink.Clear();
                    LedgerOrchestrator.RecalculateAndPatch();
                    int cleanupAdjustments = sink.Count(a => a != null && a.Type == GameActionType.StockPoolAdjustment);
                    StockPoolReference.LoadFrom(referenceSnapshot, "in-game-test-restore");
                    string note = $"rowsRemoved={removed.Count.ToString(IC)} eventsRemoved={eventsRemoved.ToString(IC)} " +
                        $"cleanupAdjustments={cleanupAdjustments.ToString(IC)}";
                    if (cleanupAdjustments > 0 && settled)
                        ParsekLog.Warn(Tag, $"Cheat timeline cycle cleanup: the restoring recalculation wanted to adjust " +
                            $"a pool ({note})");
                    else
                        ParsekLog.Verbose(Tag, $"Cheat timeline cycle cleanup: {note}");
                }
                finally
                {
                    KspStatePatcher.StockPoolAdjustmentSinkForTesting = priorSink;
                }
            }
        }

        // ------------------------------------------------------------------------------
        // Hack Gravity
        // ------------------------------------------------------------------------------

        [InGameTest(Category = Category,
            Description = "Hack Gravity refused on the real widget: the debug screen's HackGravity (live or its prefab) gets the toggle on, a slider move to 2.5 and a direct SetGravityFactor(3) through stock's own methods; every body's GeeASL stays unchanged, the toggle stays off, the slider and the factor stay at 1, and each refusal logs its line. Every body's gravity and the widget's fields are put back afterwards.")]
        public void HackGravityWidgetLeavesGravityAlone()
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null || bodies.Count == 0)
            {
                InGameAssert.Skip("FlightGlobals.Bodies is empty in this scene");
                return;
            }
            HackGravity[] widgets = UnityEngine.Resources.FindObjectsOfTypeAll<HackGravity>();
            HackGravity w = widgets == null ? null
                : widgets.FirstOrDefault(x => x != null && x.gameObject.scene.IsValid())
                  ?? widgets.FirstOrDefault(x => x != null);
            if (w == null)
            {
                InGameAssert.Skip("no HackGravity widget is loaded (the debug screen's cheats page was never built)");
                return;
            }
            if (w.toggle == null || w.factorSlider == null)
            {
                InGameAssert.Skip("the HackGravity widget has no toggle or slider");
                return;
            }

            MethodInfo onToggle = AccessTools.Method(typeof(HackGravity), "OnToggleChanged", new[] { typeof(bool) });
            MethodInfo onSlider = AccessTools.Method(typeof(HackGravity), "OnSliderChanged", new[] { typeof(float) });
            MethodInfo setFactor = AccessTools.Method(typeof(HackGravity), "SetGravityFactor", new[] { typeof(double) });
            MethodInfo createOriginal = AccessTools.Method(typeof(HackGravity), "CreateOriginalGeeForces", Type.EmptyTypes);
            FieldInfo hackedField = AccessTools.Field(typeof(HackGravity), "hacked");
            FieldInfo originalField = AccessTools.Field(typeof(HackGravity), "originalGeeForces");
            InGameAssert.IsTrue(onToggle != null && onSlider != null && setFactor != null && createOriginal != null
                && hackedField != null && originalField != null, "HackGravity's stock members must resolve");
            // A stock call on an unbound method would change gravity: check the binding first.
            InGameAssert.IsTrue(IsBoundBy(onToggle, typeof(HackGravityTogglePatch), out string d1), "toggle patch: " + d1);
            InGameAssert.IsTrue(IsBoundBy(onSlider, typeof(HackGravitySliderPatch), out string d2), "slider patch: " + d2);
            InGameAssert.IsTrue(IsBoundBy(setFactor, typeof(HackGravityPatch), out string d3), "factor patch: " + d3);

            var gee = new Dictionary<CelestialBody, double>();
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i] != null) gee[bodies[i]] = bodies[i].GeeASL;
            var original = (Dictionary<CelestialBody, double>)originalField.GetValue(w);
            var originalCopy = original != null ? new Dictionary<CelestialBody, double>(original) : null;
            double factorBefore = w.gravityFactor;
            bool hackedBefore = (bool)hackedField.GetValue(w);
            bool toggleBefore = w.toggle.isOn;
            float sliderBefore = w.factorSlider.value;
            bool sliderInteractableBefore = w.factorSlider.interactable;
            bool resetInteractableBefore = w.resetButton != null && w.resetButton.interactable;

            var captured = new List<string>();
            Action<string> priorObserver = ParsekLog.TestObserverForTesting;
            ParsekLog.TestObserverForTesting = line => { captured.Add(line); priorObserver?.Invoke(line); };
            try
            {
                if (hackedBefore || GravityHackDetector.IsHackedFactor(factorBefore))
                {
                    InGameAssert.Skip($"the widget is already hacked (factor={factorBefore.ToString("R", IC)} " +
                        $"hacked={hackedBefore}); Parsek's load-time restore should have reset it");
                    return;
                }

                onToggle.Invoke(w, new object[] { true });
                AssertGravityUnchanged(gee, "toggle on");
                InGameAssert.IsFalse(w.toggle.isOn, "the refused toggle must be set back off");
                InGameAssert.IsFalse((bool)hackedField.GetValue(w), "the refused toggle must not set the hack flag");
                InGameAssert.IsTrue(captured.Any(l => l.Contains("Refused the Alt+F12 Hack Gravity toggle")),
                    "the toggle refusal must log its line");

                onSlider.Invoke(w, new object[] { 2.5f });
                AssertGravityUnchanged(gee, "slider 2.5");
                InGameAssert.ApproxEqual(1f, w.factorSlider.value, 0.0001f, "the refused slider must be put back to 1");
                InGameAssert.IsTrue(captured.Any(l => l.Contains("Refused the Alt+F12 Hack Gravity slider")),
                    "the slider refusal must log its line");

                // A direct factor write (another mod's call): stock indexes its own table, so build it first.
                createOriginal.Invoke(w, null);
                setFactor.Invoke(w, new object[] { 3.0 });
                AssertGravityUnchanged(gee, "SetGravityFactor(3)");
                InGameAssert.ApproxEqual(1.0, w.gravityFactor, 1e-9, "a held factor write must store factor 1");
                InGameAssert.IsTrue(captured.Any(l => l.Contains("Held a Hack Gravity factor write at 1")),
                    "the held factor write must log its line");

                ParsekLog.Info(Tag, $"Hack Gravity refused on the real widget (live={w.gameObject.scene.IsValid()}): " +
                    $"toggle, slider 2.5 and SetGravityFactor(3) left GeeASL unchanged on {gee.Count.ToString(IC)} bodies");
            }
            finally
            {
                ParsekLog.TestObserverForTesting = priorObserver;
                foreach (KeyValuePair<CelestialBody, double> kv in gee)
                    if (kv.Key != null && kv.Key.GeeASL != kv.Value) kv.Key.GeeASL = kv.Value;
                if (original != null)
                {
                    original.Clear();
                    if (originalCopy != null)
                        foreach (KeyValuePair<CelestialBody, double> kv in originalCopy) original[kv.Key] = kv.Value;
                }
                w.gravityFactor = factorBefore;
                hackedField.SetValue(w, hackedBefore);
                w.toggle.SetIsOnWithoutNotify(toggleBefore);
                w.factorSlider.SetValueWithoutNotify(sliderBefore);
                w.factorSlider.interactable = sliderInteractableBefore;
                if (w.resetButton != null) w.resetButton.interactable = resetInteractableBefore;
            }
        }

        private static void AssertGravityUnchanged(Dictionary<CelestialBody, double> gee, string label)
        {
            foreach (KeyValuePair<CelestialBody, double> kv in gee)
            {
                if (kv.Key == null) continue;
                InGameAssert.IsTrue(kv.Key.GeeASL == kv.Value,
                    $"{label}: {kv.Key.bodyName} GeeASL changed {kv.Value.ToString("R", IC)} -> {kv.Key.GeeASL.ToString("R", IC)}");
            }
        }

        // ------------------------------------------------------------------------------
        // Regenerate contracts
        // ------------------------------------------------------------------------------

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "Regenerate contracts reads the live committed-future index: the RebuildContracts prefix and finalizer are bound, the live Active contracts and the live index give the blocker set, the click reservation judges their summed cancel penalties, and the Regenerate decision agrees with both (allowed and logged when neither refuses). Stock's RebuildContracts itself is not called: it would replace the offered contracts of the test career.")]
        public void RegenerateContractsDecisionReadsTheLiveIndex()
        {
            Contracts.ContractSystem system = Contracts.ContractSystem.Instance;
            if (system == null || system.Contracts == null)
            {
                InGameAssert.Skip("requires a career game with the ContractSystem singleton");
                return;
            }
            InGameAssert.IsTrue(IsBoundBy(ContractSystemRebuildContractsScopePatch.ResolveTargetMethodForTesting(),
                typeof(ContractSystemRebuildContractsScopePatch), out string detail), "RebuildContracts patch: " + detail);
            InGameAssert.IsFalse(ContractSystemRebuildContractsScopePatch.InRebuildContracts,
                "no RebuildContracts scope may be left open");

            var active = new List<ContractSystemRebuildContractsScopePatch.ActiveContract>();
            for (int i = 0; i < system.Contracts.Count; i++)
            {
                Contracts.Contract c = system.Contracts[i];
                if (c == null || c.ContractState != Contracts.Contract.State.Active) continue;
                string key = c.ContractGuid.ToString();
                active.Add(new ContractSystemRebuildContractsScopePatch.ActiveContract(key, c.Title ?? key,
                    ClickReservationGate.MoneyOf(c)));
            }
            CommittedFutureIndex index = CommittedFutureIndexCache.Current;
            double now = CommittedFutureIndexCache.CurrentUT();
            var blockers = ContractSystemRebuildContractsScopePatch.FindRebuildBlockers(index, now, active);
            if (blockers.Count > 0)
            {
                // The refusal path shows the blocked dialog; the blocker set is the decision.
                ParsekLog.Info(Tag, $"Regenerate contracts would be refused: active={active.Count.ToString(IC)} " +
                    $"blockers={blockers.Count.ToString(IC)} (dialog path not driven)");
                return;
            }
            ContractClickEffect summed;
            ContractClickRefusal reserve = ContractSystemRebuildContractsScopePatch.EvaluateRebuildReserve(
                ClickReservationGate.Current(), active, now, ClickReservationGate.RepLossDeclined(), out summed);
            if (reserve.Refused)
            {
                ParsekLog.Info(Tag, $"Regenerate contracts would be refused: active={active.Count.ToString(IC)} " +
                    $"reservePool={reserve.Pool} shortfall={reserve.Shortfall.ToString("R", IC)} (dialog path not driven)");
                return;
            }

            var captured = new List<string>();
            Action<string> priorObserver = ParsekLog.TestObserverForTesting;
            ParsekLog.TestObserverForTesting = line => { captured.Add(line); priorObserver?.Invoke(line); };
            bool allowed;
            try
            {
                allowed = ContractSystemRebuildContractsScopePatch.ShouldAllowRebuildContracts(active);
            }
            finally
            {
                ParsekLog.TestObserverForTesting = priorObserver;
            }
            InGameAssert.IsTrue(allowed, "with no Active contract resolved later by the committed timeline, Regenerate must be allowed");
            InGameAssert.IsTrue(captured.Any(l => l.Contains("allowing ContractSystem.RebuildContracts")),
                "the allowed Regenerate must log its line");
            ParsekLog.Info(Tag, $"Regenerate contracts allowed on the live index: active={active.Count.ToString(IC)} blockers=0");
        }

        // ------------------------------------------------------------------------------
        // Rendezvous with a ghost
        // ------------------------------------------------------------------------------

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The Rendezvous cheat with a Parsek ghost map vessel as the target: stock FlightGlobals.SetShipOrbitRendezvous(ghost, 500 m, 0) is refused by the bound prefix, the active vessel keeps its body, orbit and landed state, and the refusal logs its line. Skips when no ghost map vessel exists in this flight.")]
        public void RendezvousWithAGhostIsRefused()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (FlightGlobals.fetch == null || active == null)
            {
                InGameAssert.Skip("requires an active vessel in FLIGHT");
                return;
            }
            Vessel ghost = null;
            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int i = 0; vessels != null && i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v != null && v != active && GhostMapPresence.IsGhostMapVessel(v.persistentId))
                {
                    ghost = v;
                    break;
                }
            }
            if (ghost == null)
            {
                InGameAssert.Skip("no Parsek ghost map vessel exists in this flight (needs a committed recording's ghost on the map)");
                return;
            }
            // Stock would move the active vessel: never call it unless the refusal is bound.
            MethodBase target = AccessTools.Method(typeof(FlightGlobals), nameof(FlightGlobals.SetShipOrbitRendezvous));
            InGameAssert.IsTrue(IsBoundBy(target, typeof(CheatRendezvousTargetPatch), out string detail),
                "Rendezvous patch: " + detail);

            CelestialBody bodyBefore = active.mainBody;
            double smaBefore = active.orbit != null ? active.orbit.semiMajorAxis : double.NaN;
            double eccBefore = active.orbit != null ? active.orbit.eccentricity : double.NaN;
            bool landedBefore = active.Landed;
            bool splashedBefore = active.Splashed;
            Vector3d relBefore = active.CoMD - active.mainBody.position;

            var captured = new List<string>();
            Action<string> priorObserver = ParsekLog.TestObserverForTesting;
            ParsekLog.TestObserverForTesting = line => { captured.Add(line); priorObserver?.Invoke(line); };
            try
            {
                FlightGlobals.fetch.SetShipOrbitRendezvous(ghost, new Vector3d(500.0, 0.0, 0.0), Vector3d.zero);
            }
            finally
            {
                ParsekLog.TestObserverForTesting = priorObserver;
            }

            InGameAssert.IsTrue(active.mainBody == bodyBefore, "the active vessel must keep its body");
            InGameAssert.AreEqual(landedBefore, active.Landed, "the active vessel must keep its landed state");
            InGameAssert.AreEqual(splashedBefore, active.Splashed, "the active vessel must keep its splashed state");
            if (active.orbit != null && !double.IsNaN(smaBefore))
            {
                InGameAssert.ApproxEqual(smaBefore, active.orbit.semiMajorAxis, Math.Max(1.0, Math.Abs(smaBefore) * 1e-6),
                    "the active vessel's semi-major axis must not change");
                InGameAssert.ApproxEqual(eccBefore, active.orbit.eccentricity, 1e-6,
                    "the active vessel's eccentricity must not change");
            }
            double moved = ((active.CoMD - active.mainBody.position) - relBefore).magnitude;
            InGameAssert.IsTrue(moved < 50.0,
                $"the active vessel must not be moved to the ghost (moved {moved.ToString("F1", IC)} m)");
            InGameAssert.IsTrue(captured.Any(l => l.Contains("Rendezvous cheat refused")),
                "the refused rendezvous must log its line");
            ParsekLog.Info(Tag, $"Rendezvous with ghost pid={ghost.persistentId.ToString(IC)} refused; active vessel " +
                $"'{active.vesselName}' moved {moved.ToString("F2", IC)} m");
        }
    }
}
