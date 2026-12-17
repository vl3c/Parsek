using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The wall-clock tail of the <c>RecalculateAndPatch complete</c> line, the one part of a
    /// recalculation's log that differs from run to run: a golden transcript strips it.
    /// </summary>
    internal static class RecalculationTimingText
    {
        internal const string Pattern =
            @" in \d+\.\d ms \(prepare=\d+\.\d project=\d+\.\d walk=\d+\.\d reconcile=\d+\.\d " +
            @"crew=\d+\.\d patch=\d+\.\d science=\d+\.\d\)";

        private static readonly Regex Tail = new Regex("(?<=RecalculateAndPatch complete: \\d+ actions walked)" + Pattern);

        internal static string Strip(string line) => Tail.Replace(line, "");
    }

    [Collection("Sequential")]
    public class RecalculationTimingTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly CultureInfo savedCulture = Thread.CurrentThread.CurrentCulture;

        public RecalculationTimingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
        }

        public void Dispose()
        {
            Thread.CurrentThread.CurrentCulture = savedCulture;
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Fact]
        public void Mark_ChargesTheTimeSinceTheLastMark_ToTheNamedPhaseOnly()
        {
            var timing = new RecalculationTiming();
            timing.Mark(RecalculationPhase.Prepare);
            Thread.Sleep(20);
            timing.Mark(RecalculationPhase.Walk);
            timing.Mark(RecalculationPhase.Patch);

            Assert.True(timing.PhaseMilliseconds(RecalculationPhase.Walk) >= 10.0);
            Assert.Equal(0.0, timing.PhaseMilliseconds(RecalculationPhase.Project));
            double sum = 0.0;
            foreach (RecalculationPhase phase in Enum.GetValues(typeof(RecalculationPhase)))
                sum += timing.PhaseMilliseconds(phase);
            Assert.Equal(timing.TotalMilliseconds, sum, 6);
        }

        [Fact]
        public void CompleteLine_EndsWithTheTiming_InTheInvariantCulture()
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            LedgerOrchestrator.RecalculateAndPatch(utCutoff: 150.0);

            string line = Assert.Single(logLines, l => l.Contains("RecalculateAndPatch complete:"));
            Assert.Matches("RecalculateAndPatch complete: 0 actions walked" + RecalculationTimingText.Pattern + "$", line);
            Assert.EndsWith("RecalculateAndPatch complete: 0 actions walked", RecalculationTimingText.Strip(line));
        }
    }
}
