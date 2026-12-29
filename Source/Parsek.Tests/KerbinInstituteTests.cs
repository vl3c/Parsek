using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Kerbin Environmental Institute (KEI) pays the science of every space center area at once,
    /// by itself two seconds after the player enters the Space Center. The results are booked
    /// once each, a rewind to before them never pays them twice, and one payment recalculates
    /// the career once (todo KEI-SCIENCE-RECALC-PER-RESULT). The stand-in below carries the
    /// method shapes of version 1.2.10.7.
    /// </summary>
    [Collection("Sequential")]
    public class KerbinInstituteTests : IDisposable
    {
        private const int Results = 24;
        private const float Each = 1.5f;
        private const float Seed = 3f;

        private readonly List<string> logLines = new List<string>();
        private int walks;

        public KerbinInstituteTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = () => false;
            ResetAll();
        }

        public void Dispose()
        {
            ResetStores();
            KspStatePatcher.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetStores()
        {
            LedgerTimelineSignal.OnTimelineDataChanged = null;
            LiveRecalcBatch.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
        }

        private void ResetAll()
        {
            ResetStores();
            GameStateRecorder.TagResolverForTesting = () => "";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => false;
            GameStateRecorder.HasActiveUncommittedTreeProviderForTesting = () => false;
            // Every recalculation walk ends by raising this signal once.
            LedgerTimelineSignal.OnTimelineDataChanged = () => walks++;
            walks = 0;
        }

#pragma warning disable IDE0051, IDE0060
        private class KeiShape
        {
            private void GainCompletedScience(List<ScienceExperiment> experiments) { }
            private void GainScience(List<ScienceExperiment> experiments, bool analyze) { }
            private void Report(ScienceExperiment experiment, float gain) { }
        }

        private class OtherShape
        {
            private void GainScience(List<ScienceExperiment> experiments, bool analyze) { }
        }
#pragma warning restore IDE0051, IDE0060

        [Fact]
        public void BothPayMethodsResolve_AndAMissingOneIsNamed()
        {
            var missing = new List<string>();
            Assert.Equal(new[] { "GainScience", "GainCompletedScience" },
                KerbinInstituteCompat.FindPayMethods(typeof(KeiShape), missing).Select(m => m.Name).ToArray());
            Assert.Empty(missing);

            Assert.Equal("GainScience", Assert.Single(
                KerbinInstituteCompat.FindPayMethods(typeof(OtherShape), missing)).Name);
            Assert.Equal(new[] { "GainCompletedScience" }, missing.ToArray());

            Assert.Null(KerbinInstituteCompat.ResolveType());
            Assert.Empty(KerbinInstituteCompat.FindPayMethods(null, null));
        }

        [Fact]
        public void OnePayment_BooksEachResultOnce_AndRecalculatesOnce()
        {
            SeedCareer();
            Pay(2000.0, inBatch: false);
            Assert.Equal(Results, walks);
            double perResult = LedgerOrchestrator.Science.GetRunningScience();

            ResetAll();
            SeedCareer();
            Pay(2000.0, inBatch: true);

            Assert.Equal(1, walks);
            Assert.False(LiveRecalcBatch.IsOpen);
            Assert.Contains(logLines, l => l.Contains("Coalesced live-event recalc: site=kei-science")
                && l.Contains("absorbed=" + Results.ToString(CultureInfo.InvariantCulture)));
            GameAction[] rows = Rows();
            Assert.Equal(Results, rows.Length);
            Assert.All(rows, r => Assert.True(string.IsNullOrEmpty(r.RecordingId)));
            Assert.Equal(Seed + Results * Each, LedgerOrchestrator.Science.GetRunningScience(), 3);
            Assert.Equal(perResult, LedgerOrchestrator.Science.GetRunningScience(), 6);
        }

        // The automatic modes pay again at the first Space Center visit after a rewind, because
        // the rewound game does not have the science yet.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RewoundToBeforeThePayment_PaidAgain_CountsOnce(bool inBatch)
        {
            SeedCareer();
            Pay(2000.0, inBatch);
            StockShadowTakeBack.AddBreakForTesting(Rows().Max(r => r.CaptureSequence), 1000.0, "PlainRewind");
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineUT(1000.0);
            Assert.Equal(Seed, LedgerOrchestrator.Science.GetRunningScience(), 3);
            // The rewound game reads each result as not collected yet, so the mod pays it.
            float committed;
            Assert.False(ScienceSubjectPatch.TryResolveCommittedScience(SubjectId(0), out committed));

            Pay(1002.0, inBatch);

            Assert.Equal(2 * Results, Rows().Length);
            Assert.Equal(Seed + Results * Each, LedgerOrchestrator.Science.GetRunningScience(), 3);
            Assert.True(ScienceSubjectPatch.TryResolveCommittedScience(SubjectId(0), out committed));
            Assert.Equal((double)Each, (double)committed, 3);

            // The clock passes the first payment's date: nothing is paid a second time.
            LedgerOrchestrator.RecalculateAndPatch();
            Assert.Equal(Seed + Results * Each, LedgerOrchestrator.Science.GetRunningScience(), 3);
            Assert.All(Rows(), r => Assert.Equal(r.UT < 1500.0 ? Each : 0.0, (double)r.EffectiveScience, 3));
        }

        [Fact]
        public void TheBatchClosesOnlyWhatItOpened()
        {
            LiveRecalcBatch.Begin("outer");
            KerbinInstituteCompat.CloseBatch(false);
            Assert.True(LiveRecalcBatch.IsOpen);
            LiveRecalcBatch.End("outer", null);

            Assert.True(KerbinInstituteCompat.OpenBatch());
            Assert.True(LiveRecalcBatch.IsOpen);
            KerbinInstituteCompat.CloseBatch(true);
            Assert.False(LiveRecalcBatch.IsOpen);
        }

        private static string SubjectId(int i)
            => "temperatureScan@KerbinSrfLandedArea" + i.ToString(CultureInfo.InvariantCulture);

        private static GameAction[] Rows()
            => Ledger.Actions.Where(a => a.Type == GameActionType.ScienceEarning).ToArray();

        private void SeedCareer()
        {
            Ledger.AddAction(new GameAction
                { ActionId = "seed-f", UT = 0.0, Type = GameActionType.FundsInitial, InitialFunds = 25000f });
            Ledger.AddAction(new GameAction
                { ActionId = "seed-s", UT = 0.0, Type = GameActionType.ScienceInitial, InitialScience = Seed });
            Ledger.AddAction(new GameAction
                { ActionId = "seed-r", UT = 0.0, Type = GameActionType.ReputationInitial, InitialReputation = 5f });
            LedgerOrchestrator.RecalculateAndPatch();
            walks = 0;
        }

        /// <summary>One call of the mod's pay method: a stock science callback per area, no
        /// vessel, the whole cap each.</summary>
        private static void Pay(double ut, bool inBatch)
        {
            var recorder = new GameStateRecorder();
            bool opened = inBatch && KerbinInstituteCompat.OpenBatch();
            for (int i = 0; i < Results; i++)
            {
                recorder.SetLatestScienceChangeCaptureForTesting(new GameStateRecorder.RecentScienceChangeCapture
                    { Ut = ut, ReasonKey = "VesselRecovery", Delta = Each, RecordingId = "", Valid = true });
                recorder.CaptureScienceSubject(Each, SubjectId(i), Each, Each, 1f, ut, null, null);
            }
            KerbinInstituteCompat.CloseBatch(opened);
        }
    }
}
