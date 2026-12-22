using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Covers the two "Parsek's OnLoad runs before KSP finished loading its currency
    /// ScenarioModules" defects found by the `L3-career-science-recover` flight 3
    /// (run 2026-08-19_1912):
    ///
    /// <list type="bullet">
    /// <item>CAREER-SCIENCE-SEED-LOST-ON-FLIGHT-ROUTE - the deferred ledger seed ran
    /// synchronously inside OnLoad (a coroutine body runs up to its first yield on the
    /// calling frame) with only <c>Funding</c> loaded, so science and reputation were
    /// never seeded.</item>
    /// <item>CAREER-TRANSMIT-SCIENCE-EMITS-NO-CORROBORATING-EVENT - the recorder's
    /// resource baselines were left NaN for the same reason, and an unseeded baseline
    /// silently eats the first real currency change of the scene.</item>
    /// </list>
    ///
    /// <para>
    /// The seeding DECISION is pure and tested directly. The WIRING runs inside
    /// coroutines on a ScenarioModule and reads Unity singletons, so it is held by
    /// source-text gates - the same pattern the other ParsekScenario hookup tests use
    /// (see <c>RouteGoBackRewindReconcileTests.HandleRewindOnLoad_*</c>).
    /// </para>
    /// </summary>
    [Collection("Sequential")]
    public class CareerSeedReadinessTests
    {
        // ------------------------------------------------------------------
        // The pure seeding decision
        // ------------------------------------------------------------------

        [Fact]
        public void SeedBaselineIfUnseeded_FillsOnlyUnseededBaselines()
        {
            // Unseeded + singleton present: take the live value.
            Assert.Equal(103.0, GameStateRecorder.SeedBaselineIfUnseeded(
                currentBaseline: double.NaN, singletonPresent: true, singletonValue: 103.0));

            // Already seeded: leave it alone. Overwriting here would discard every change
            // between the old baseline and now - the exact swallow this seeding prevents.
            Assert.Equal(103.0, GameStateRecorder.SeedBaselineIfUnseeded(
                currentBaseline: 103.0, singletonPresent: true, singletonValue: 106.6));
        }

        [Fact]
        public void SeedBaselineIfUnseeded_AbsentSingletonLeavesBaselineUnseeded()
        {
            // A value read from an absent singleton would be a fabricated zero, which is a
            // large false delta on the next real change. Stay NaN and retry later.
            Assert.True(double.IsNaN(GameStateRecorder.SeedBaselineIfUnseeded(
                currentBaseline: double.NaN, singletonPresent: false, singletonValue: 0.0)));
        }

        [Fact]
        public void SeedBaselineIfUnseeded_ZeroIsARealBaselineNotAnUnseededOne()
        {
            // A career that genuinely starts at reputation 0 / science 0 must end up SEEDED
            // at 0, not stuck unseeded - otherwise its first award is swallowed too.
            double seeded = GameStateRecorder.SeedBaselineIfUnseeded(
                currentBaseline: double.NaN, singletonPresent: true, singletonValue: 0.0);
            Assert.Equal(0.0, seeded);
            Assert.False(double.IsNaN(seeded));

            // And a seeded zero is never re-seeded.
            Assert.Equal(0.0, GameStateRecorder.SeedBaselineIfUnseeded(
                currentBaseline: 0.0, singletonPresent: true, singletonValue: 55.0));
        }

        // ------------------------------------------------------------------
        // Wiring gates
        // ------------------------------------------------------------------

        [Fact]
        public void DeferredSeed_YieldsBeforeProbingAndWaitsForEveryCurrencySingleton()
        {
            string body = ReadMethodBody(
                "private IEnumerator DeferredSeedAndRecalculate()",
                "LoadTimeSweep.SweepDiscardedAnAttempt(");

            int firstYield = body.IndexOf("yield return null;", StringComparison.Ordinal);

            // The first PROBE is whichever readiness read appears earliest - the
            // all-present helper or a bare singleton read. Anchoring on only one of them
            // would let the gate pass while the other one still ran before any yield.
            int firstProbe = EarliestIndexOf(body,
                "CurrencyScenarioReadiness.",
                "Funding.Instance",
                "ResearchAndDevelopment.Instance",
                "Reputation.Instance");

            Assert.True(firstYield >= 0,
                "DeferredSeedAndRecalculate must yield at least once");
            Assert.True(firstProbe >= 0,
                "DeferredSeedAndRecalculate must probe the currency singletons");
            Assert.True(firstYield < firstProbe,
                "DeferredSeedAndRecalculate must yield BEFORE its first readiness probe. " +
                "StartCoroutine runs the body synchronously up to the first yield, and OnLoad " +
                "is called from the middle of KSP's ScenarioRunner.LoadModules - so a probe " +
                "before the yield sees whichever currency modules happen to precede Parsek's " +
                "in the save and seeds only those.");

            // Anchor the LOOP CONDITION itself, not just any mention of the helper: the
            // diagnostic line below the loop also calls AllExpectedPresent(), so a bare
            // Assert.Contains stays green even if the wait is rewritten to spin on Funding
            // alone - which is the original defect.
            string waitLine = FindNormalizedLineContaining(body, "while (maxWait-- > 0");
            Assert.False(waitLine == null,
                "DeferredSeedAndRecalculate must keep a bounded 'while (maxWait-- > 0 ...)' " +
                "singleton wait");
            Assert.Contains("!CurrencyScenarioReadiness.AllExpectedPresent()", waitLine);

            // KSP-SETTINGS-AUDIT S4: the phase-2 wait is keyed on the positive OnLoad-done
            // signal, never on a non-zero pool (a zero-funds career paid 600 frames).
            string valueWaitLine = FindNormalizedLineContaining(body, "while (maxValueWait-- > 0");
            Assert.False(valueWaitLine == null,
                "DeferredSeedAndRecalculate must keep a bounded phase-2 wait");
            Assert.Contains("!CurrencyScenarioReadiness.AllPresentLoaded()", valueWaitLine);
            Assert.DoesNotContain("== 0", valueWaitLine);
        }

        [Fact]
        public void CareerExpectsAllThreeSingletonsNotAnyOne()
        {
            // The "any one is enough" gate is what dropped the science seed: in career the
            // expected set is all three, and covering it needs every one of them.
            var expected = CurrencyScenarioReadiness.ExpectedFor(Game.Modes.CAREER);
            Assert.Equal(CurrencySingletons.All, expected);
            Assert.False(CurrencyScenarioReadiness.Covers(expected, CurrencySingletons.Funding));
            Assert.False(CurrencyScenarioReadiness.Covers(expected,
                CurrencySingletons.Funding | CurrencySingletons.Reputation));
            Assert.True(CurrencyScenarioReadiness.Covers(expected, CurrencySingletons.All));
        }

        [Fact]
        public void BudgetDeductionAndRewindAdjustment_WaitOnlyForTheModesSingletons()
        {
            string budget = ReadMethodBody(
                "private IEnumerator ApplyBudgetDeductionWhenReady()",
                "if (budgetDeductionApplied)");
            string budgetWait = FindNormalizedLineContaining(budget, "while (maxWait-- > 0");
            Assert.False(budgetWait == null, "ApplyBudgetDeductionWhenReady must keep a bounded wait");
            Assert.Contains("!CurrencyScenarioReadiness.AllExpectedPresent()", budgetWait);

            string rewind = ReadMethodBody(
                "private IEnumerator ApplyRewindResourceAdjustment()",
                "LedgerOrchestrator.RecalculateAndPatch(");
            string rewindWait = FindNormalizedLineContaining(rewind, "while (maxWait-- > 0");
            Assert.False(rewindWait == null, "ApplyRewindResourceAdjustment must keep a bounded wait");
            Assert.Contains("!CurrencyScenarioReadiness.AllExpectedPresent()", rewindWait);
        }

        [Fact]
        public void BudgetDeduction_WalksThroughTheRevertCutoffHelper()
        {
            // REVERT-AFTER-REWIND-WALKS-PAST-THE-CLOCK: the revert follow-up walk must take the
            // current-UT cutoff when committed rows lie ahead, which only the helper decides; a
            // plain RecalculateAndPatch() here patched the committed future into the pools.
            string budget = ReadMethodBody(
                "private IEnumerator ApplyBudgetDeductionWhenReady()",
                "internal static void RecalculateAndPatchAfterRevert(");
            Assert.Contains("RecalculateAndPatchAfterRevert(HighLogic.LoadedScene,", budget);
            Assert.DoesNotContain("LedgerOrchestrator.RecalculateAndPatch(", budget);
            Assert.Contains("KerbalsModule.ReadLoadedSaveUT()", budget);
        }

        [Fact]
        public void OnLoad_StartsTheRecorderBaselineTopUpRightAfterSubscribe()
        {
            string source = ReadParsekScenarioSource();

            int subscribeIdx = source.IndexOf(
                "stateRecorder.Subscribe();", StringComparison.Ordinal);
            Assert.True(subscribeIdx >= 0, "stateRecorder.Subscribe() call site missing");

            int topUpIdx = source.IndexOf(
                "StartCoroutine(SeedRecorderResourceBaselinesWhenReady(stateRecorder));",
                StringComparison.Ordinal);
            Assert.True(topUpIdx > subscribeIdx,
                "OnLoad must start SeedRecorderResourceBaselinesWhenReady AFTER Subscribe(): " +
                "Subscribe seeds from whatever singletons exist at that instant, and any " +
                "baseline it leaves NaN eats the first currency change of the scene.");
        }

        [Fact]
        public void RecoveryProcessingCompletion_IsSubscribedAndUnsubscribed()
        {
            string source = ReadParsekScenarioSource();

            Assert.Contains(
                "GameEvents.onVesselRecoveryProcessingComplete.Add(OnVesselRecoveryProcessingComplete);",
                source);
            // Subscribed once, removed on the re-subscribe path, OnDestroy and the load-fault
            // hold's release (ReleaseLoadEventSubscriptionsForHold).
            Assert.Equal(3, CountOccurrences(source,
                "GameEvents.onVesselRecoveryProcessingComplete.Remove(OnVesselRecoveryProcessingComplete);"));
        }

        [Fact]
        public void RecoveryProcessingCompletion_HandlerActuallyRefreshesThePayout()
        {
            // Wiring alone is not the contract. Gutting the handler body, or dropping just the
            // refresh call, leaves the subscription gate green while the zero-payout /
            // below-threshold suppression silently regresses to permanent-unknown - every
            // such recovery would then queue a pending request that never pairs.
            string body = ReadMethodBody(
                "private void OnVesselRecoveryProcessingComplete(",
                "private void OnVesselRecovered(");

            Assert.Contains("RecoveryPayoutContextStore.TryRefreshPayoutFromCompletion(", body);
            Assert.Contains("recoveryDialog.fundsEarned", body);
            Assert.Contains("recoveryDialog.beforeMissionFunds", body);
            Assert.Contains("recoveryDialog.totalFunds", body);
            // KSP fires completion with a null dialog on its early-out and `quick` paths.
            Assert.Contains("if (recoveryDialog == null) return;", body);
        }

        // ------------------------------------------------------------------

        private static string ReadParsekScenarioSource()
        {
            string projectRoot = Path.GetFullPath(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", ".."));
            string scenarioPath = Path.Combine(projectRoot,
                "Source", "Parsek", "Controllers", "ParsekScenario.cs");
            if (!File.Exists(scenarioPath))
            {
                scenarioPath = Path.Combine(projectRoot, "Parsek", "Controllers", "ParsekScenario.cs");
            }
            Assert.True(File.Exists(scenarioPath),
                $"ParsekScenario.cs not found at {scenarioPath}");
            return SourceScanText.StripCSharpComments(ParsekScenarioSourceFiles.ReadText(scenarioPath));
        }

        private static string ReadMethodBody(string signature, string endAnchor)
        {
            string source = ReadParsekScenarioSource();
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, $"'{signature}' not found in ParsekScenario.cs");
            int end = source.IndexOf(endAnchor, start, StringComparison.Ordinal);
            Assert.True(end > start,
                $"end anchor '{endAnchor}' not found after '{signature}'");
            return source.Substring(start, end - start);
        }

        /// <summary>
        /// Returns the first line containing <paramref name="marker"/> with runs of whitespace
        /// collapsed, so a gate can assert on a condition that may be wrapped across lines or
        /// re-indented. Null when no line matches.
        /// </summary>
        private static string FindNormalizedLineContaining(string body, string marker)
        {
            string[] lines = body.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].IndexOf(marker, StringComparison.Ordinal) < 0)
                    continue;

                // Fold the following line in too: a long condition is commonly wrapped.
                string joined = lines[i] + " " + (i + 1 < lines.Length ? lines[i + 1] : "");
                return System.Text.RegularExpressions.Regex.Replace(joined, @"\s+", " ").Trim();
            }
            return null;
        }

        private static int EarliestIndexOf(string haystack, params string[] needles)
        {
            int best = -1;
            for (int i = 0; i < needles.Length; i++)
            {
                int idx = haystack.IndexOf(needles[i], StringComparison.Ordinal);
                if (idx < 0) continue;
                if (best < 0 || idx < best) best = idx;
            }
            return best;
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            int count = 0;
            int idx = 0;
            while ((idx = haystack.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += needle.Length;
            }
            return count;
        }
    }
}
