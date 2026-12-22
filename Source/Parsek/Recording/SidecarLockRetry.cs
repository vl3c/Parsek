using System;
using System.Globalization;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// The wait for a sidecar file that another program (a virus scanner, an indexer, a cloud
    /// sync client) holds for a moment, usually about 10 ms. A save or a load waits
    /// <see cref="RetryWaitMs"/> between two attempts, and all its waits together stop at
    /// <see cref="BudgetMs"/>: one save or one load shares one budget
    /// (<see cref="BeginScope"/>), because a flight can hold dozens of recordings and both run
    /// on the game's main thread. Outside a scope each operation has a budget of its own.
    /// Only a sharing or lock violation is waited for; every other failure is the caller's.
    /// </summary>
    internal static class SidecarLockRetry
    {
        internal const int RetryWaitMs = 25;
        internal const int BudgetMs = 250;

        /// <summary>TEST SEAM ONLY - null in the game: replaces Thread.Sleep for one wait.</summary>
        internal static Action<int> WaitForTesting;

        /// <summary>
        /// TEST SEAM ONLY - null in the game: answers <see cref="IsHeldByAnotherProgram"/> for a
        /// path, because file locks are advisory under mono on Linux, where CI runs.
        /// </summary>
        internal static Func<string, bool> HeldByAnotherProgramForTesting;

        private static int scopeDepth;
        private static string scopeName;
        private static int scopeWaitedMs;
        private static int scopeWaits;
        private static bool scopeCapReached;

        private sealed class ScopeHandle : IDisposable
        {
            private readonly Action<string> onSummary;
            private bool open = true;

            internal ScopeHandle(Action<string> onSummary)
            {
                this.onSummary = onSummary;
            }

            public void Dispose()
            {
                if (!open)
                    return;
                open = false;
                string summary = EndScope();
                if (summary != null)
                    onSummary?.Invoke(summary);
            }
        }

        /// <summary>
        /// Opens the shared wait budget of one save or one load. A scope opened inside another
        /// joins the outer one. Dispose closes it and, when anything waited, hands one summary
        /// line to <paramref name="onSummary"/> (the caller logs it; this type stays free of the
        /// logger so it adds no edge back into the kernel's dependency knot).
        /// </summary>
        internal static IDisposable BeginScope(string name, Action<string> onSummary)
        {
            if (scopeDepth == 0)
            {
                scopeName = name;
                scopeWaitedMs = 0;
                scopeWaits = 0;
                scopeCapReached = false;
            }
            scopeDepth++;
            return new ScopeHandle(scopeDepth == 1 ? onSummary : null);
        }

        private static string EndScope()
        {
            if (scopeDepth <= 0)
                return null;
            scopeDepth--;
            if (scopeDepth > 0)
                return null;
            string summary = null;
            if (scopeWaits > 0 || scopeCapReached)
            {
                summary = "Sidecar lock wait summary: scope=" + (scopeName ?? "<none>")
                    + " waits=" + scopeWaits.ToString(CultureInfo.InvariantCulture)
                    + " waitedMs=" + scopeWaitedMs.ToString(CultureInfo.InvariantCulture)
                    + " capMs=" + BudgetMs.ToString(CultureInfo.InvariantCulture)
                    + " capReached=" + (scopeCapReached ? "true" : "false");
            }
            scopeName = null;
            scopeWaitedMs = 0;
            scopeWaits = 0;
            scopeCapReached = false;
            return summary;
        }

        /// <summary>True while a save or load scope is open.</summary>
        internal static bool InScope => scopeDepth > 0;

        /// <summary>Milliseconds the open scope has waited so far (0 outside a scope).</summary>
        internal static int ScopeWaitedMs => scopeDepth > 0 ? scopeWaitedMs : 0;

        /// <summary>
        /// Waits <see cref="RetryWaitMs"/> when the budget allows another wait and returns true;
        /// returns false (no wait) when the wait would pass <see cref="BudgetMs"/>. Inside a scope
        /// the scope's budget is spent; outside one, <paramref name="localWaitedMs"/> is.
        /// </summary>
        internal static bool TryWait(ref int localWaitedMs)
        {
            bool inScope = scopeDepth > 0;
            int waited = inScope ? scopeWaitedMs : localWaitedMs;
            if (waited + RetryWaitMs > BudgetMs)
            {
                if (inScope)
                    scopeCapReached = true;
                return false;
            }
            (WaitForTesting ?? System.Threading.Thread.Sleep)(RetryWaitMs);
            if (inScope)
            {
                scopeWaitedMs += RetryWaitMs;
                scopeWaits++;
            }
            else
            {
                localWaitedMs += RetryWaitMs;
            }
            return true;
        }

        /// <summary>
        /// True when another program holds <paramref name="path"/> so that the sidecar readers
        /// (which open with <c>FileAccess.Read</c>, <c>FileShare.Read</c>) cannot open it: the
        /// open fails with a sharing or lock violation. False for a missing file and for any
        /// other failure, which a wait does not cure.
        /// </summary>
        internal static bool IsHeldByAnotherProgram(string path)
        {
            if (string.IsNullOrEmpty(path))
                return false;
            if (HeldByAnotherProgramForTesting != null)
                return HeldByAnotherProgramForTesting(path);
            if (!File.Exists(path))
                return false;
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                }
                return false;
            }
            catch (IOException ex)
            {
                return IsSharingOrLockViolation(ex);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// ERROR_SHARING_VIOLATION (32) or ERROR_LOCK_VIOLATION (33) in the low word of the
        /// HResult, the same test as <c>FileIOUtils.IsSharingViolation</c> (kept here so this type
        /// references nothing in the kernel's dependency knot).
        /// </summary>
        internal static bool IsSharingOrLockViolation(IOException ex)
        {
            int code = ex == null ? 0 : ex.HResult & 0xFFFF;
            return code == 32 || code == 33;
        }

        internal static void ResetForTesting()
        {
            WaitForTesting = null;
            HeldByAnotherProgramForTesting = null;
            scopeDepth = 0;
            scopeName = null;
            scopeWaitedMs = 0;
            scopeWaits = 0;
            scopeCapReached = false;
        }
    }
}
