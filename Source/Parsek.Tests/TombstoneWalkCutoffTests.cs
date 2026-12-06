using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REFLY-TOMBSTONE-WALK-PATCHES-THE-FUTURE: the Re-Fly merge's post-tombstone refresh walk
    /// is cut at the live clock when committed rows lie past it, so the stock patch (which
    /// Durable Save #1 follows) never carries the committed future.
    /// </summary>
    [Collection("Sequential")]
    public class TombstoneWalkCutoffTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly CultureInfo savedCulture;

        public TombstoneWalkCutoffTests()
        {
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(
                typeof(ParsekSettings).TypeHandle);
            savedCulture = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => 1000.0;
            ResetAll();
        }

        public void Dispose()
        {
            ResetAll();
            KspStatePatcher.ResetForTesting();
            ParsekScenario.CurrentTimelineUTProviderForTesting = null;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            Thread.CurrentThread.CurrentCulture = savedCulture;
        }

        private static void ResetAll()
        {
            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            GameStateRecorder.PendingScienceSubjects.Clear();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.CurrentTimelineUTProviderForTesting = null;
            ParsekLog.ResetRateLimitsForTesting();
        }

        private static void SeedRows()
        {
            Ledger.AddAction(new GameAction
            {
                UT = 100.0,
                Type = GameActionType.FundsEarning,
                FundsAwarded = 500f,
                FundsSource = FundsEarningSource.Other,
            });
            Ledger.AddAction(new GameAction
            {
                UT = 300.0,
                Type = GameActionType.ReputationEarning,
                NominalRep = 4f,
                RepSource = ReputationSource.Other,
            });
        }

        private void Refresh(double? clockUT, params string[] retiredTechNodes)
        {
            ParsekScenario.CurrentTimelineUTProviderForTesting =
                clockUT.HasValue ? (Func<double>)(() => clockUT.Value) : null;
            logLines.Clear();
            LedgerOrchestrator.RecalculateAndPatchAfterTombstones(retiredTechNodes.ToList());
        }

        [Fact]
        public void DecideTombstoneWalkCutoff_CutsAtTheClockOnlyWhenUsableAndRowsAreAhead()
        {
            Assert.Equal(250.0, LedgerOrchestrator.DecideTombstoneWalkCutoff(250.0, true, true));
            Assert.Null(LedgerOrchestrator.DecideTombstoneWalkCutoff(250.0, true, false));
            Assert.Null(LedgerOrchestrator.DecideTombstoneWalkCutoff(250.0, false, true));
            Assert.Null(LedgerOrchestrator.DecideTombstoneWalkCutoff(250.0, false, false));
        }

        [Fact]
        public void RefreshWalk_WithCommittedRowsPastTheClock_IsCutAtTheClock()
        {
            SeedRows();

            Refresh(250.0);

            Assert.Contains(logLines, l => l.Contains("[LedgerOrchestrator]")
                && l.Contains("Tombstone refresh walk cut at the clock: cutoffUT=250"));
            Assert.Contains(logLines, l => l.Contains("RecalculateAndPatch: actionsTotal=")
                && l.Contains("cutoffUT=250"));
            Assert.DoesNotContain(logLines, l => l.Contains("Tombstone refresh walk: full replay"));
            // The tombstone semantics of the walk are kept: an authoritative reduction with
            // the repeatable-record state rebuilt, only the cutoff differs.
            Assert.Contains(logLines, l => l.Contains("authoritativeReduction=True")
                && l.Contains("tombstone=True"));
        }

        [Fact]
        public void RefreshWalk_TechPatchCutoffStaysSeparateFromTheWalkCutoff()
        {
            SeedRows();

            Refresh(250.0, "basicRocketry");

            Assert.Contains(logLines, l => l.Contains("tech-tree patch enabled")
                && l.Contains("walkCutoff=250")
                && Regex_MaxValue(l));
        }

        private static bool Regex_MaxValue(string line)
        {
            return System.Text.RegularExpressions.Regex.IsMatch(line, @"techCutoff=1\.79769313486\d*E\+308");
        }

        [Fact]
        public void RefreshWalk_WithNothingPastTheClock_StaysTheFullWalk()
        {
            SeedRows();

            Refresh(400.0);

            Assert.DoesNotContain(logLines, l => l.Contains("Tombstone refresh walk cut at the clock"));
            Assert.Contains(logLines, l => l.Contains("Tombstone refresh walk: full replay")
                && l.Contains("clockUsable=True"));
            Assert.Contains(logLines, l => l.Contains("RecalculateAndPatch: actionsTotal=")
                && l.Contains("cutoffUT=null"));
        }

        [Fact]
        public void RefreshWalk_WithAClockNotYetReady_StaysTheFullWalk()
        {
            SeedRows();

            Refresh(0.0);

            Assert.DoesNotContain(logLines, l => l.Contains("Tombstone refresh walk cut at the clock"));
            Assert.Contains(logLines, l => l.Contains("Tombstone refresh walk: full replay")
                && l.Contains("clockUsable=False"));
        }
    }
}
