using System;
using System.Collections.Generic;
using System.IO;
using Parsek.InGameTests;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo BATCH-RESTORE-RETRY-LOGS-ERROR: a FLIGHT batch baseline restore whose
    /// first attempt fails and whose retry recovers must leave no ERROR line, so a
    /// lane that forbids errors does not read a recovered restore as a Parsek failure.
    /// A retry that also fails keeps its ERROR line.
    /// </summary>
    [Collection("Sequential")]
    public class BatchRestoreRetryLogLevelTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public BatchRestoreRetryLogLevelTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Fact]
        public void AttemptOneFailureBeforeRetry_LogsWarnWithDetail_NoError()
        {
            var failure = new InvalidOperationException(
                "outer", new UnauthorizedAccessException("Access to the path is denied."));

            InGameTestRunner.LogRestoreAttemptOneFailureBeforeRetry(
                "batch-complete-final-restore", failure);

            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("[TestRunner]")
                && l.Contains("Batch baseline restore attempt 1 failed (outer); retrying load once"));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("[TestRunner]")
                && l.Contains("Batch baseline restore attempt 1 failure detail (batch-complete-final-restore):")
                && l.Contains("Access to the path is denied."));
            Assert.DoesNotContain(logLines, l => l.Contains("[ERROR]"));
        }

        [Fact]
        public void AttemptOneFailureBeforeRetry_NullFailure_DoesNotThrow()
        {
            InGameTestRunner.LogRestoreAttemptOneFailureBeforeRetry("r", null);

            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("Batch baseline restore attempt 1 failure detail (r): (null exception)"));
            Assert.DoesNotContain(logLines, l => l.Contains("[ERROR]"));
        }

        [Fact]
        public void RecoveryWrapper_LogsNoErrorBeforeTheRetryResolves_AndKeepsTheFinalError()
        {
            // The coroutine needs a live Unity host, so its log order is pinned on the
            // source: no ParsekLog.Error between the method start and the success
            // return, and the final failure detail still logs at Error.
            string body = RecoveryWrapperBody();

            int helper = body.IndexOf("LogRestoreAttemptOneFailureBeforeRetry(", StringComparison.Ordinal);
            int success = body.IndexOf("yield break;", StringComparison.Ordinal);
            Assert.True(helper >= 0, "the retry branch must log through LogRestoreAttemptOneFailureBeforeRetry");
            Assert.True(success > helper, "the success return must follow the retry");

            int firstError = body.IndexOf("ParsekLog.Error(", StringComparison.Ordinal);
            Assert.True(firstError > success,
                "no ParsekLog.Error may run before a recovered retry returns");
            Assert.True(body.IndexOf("ForceRevertCampaignDiskToBaseline(", firstError, StringComparison.Ordinal) > firstError,
                "a restore that still fails after the retry logs its failure detail at Error before the disk revert");
        }

        private static string RecoveryWrapperBody()
        {
            string projectRoot = Path.GetFullPath(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = Path.Combine(projectRoot, "Source", "Parsek", "InGameTests", "InGameTestRunner.cs");
            Assert.True(File.Exists(path), $"source not found at {path}");
            string prepared = SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(path));
            const string signature = "IEnumerator RestoreBatchBaselineWithRecovery(";
            int start = prepared.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "RestoreBatchBaselineWithRecovery not found");
            Assert.True(prepared.IndexOf(signature, start + 1, StringComparison.Ordinal) < 0,
                "RestoreBatchBaselineWithRecovery declared twice");
            int open = prepared.IndexOf('{', start);
            return SourceScanText.BraceMatchedBlock(prepared, open);
        }
    }
}
