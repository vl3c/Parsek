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

        /// <summary>
        /// Opens the shared wait budget of one save or one load; every call is matched by one
        /// <see cref="EndScope"/> in a finally. A scope opened inside another joins the outer one.
        /// </summary>
        internal static void BeginScope(string name)
        {
            if (scopeDepth == 0)
            {
                scopeName = name;
                scopeWaitedMs = 0;
                scopeWaits = 0;
                scopeCapReached = false;
            }
            scopeDepth++;
        }

        /// <summary>
        /// Closes one <see cref="BeginScope"/>. When the outermost scope closes after anything
        /// waited, returns the one summary line for the caller to log (this type stays free of
        /// the logger so it adds no edge back into the kernel's dependency knot); else null.
        /// </summary>
        internal static string EndScope()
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
        /// Waits while another program holds <paramref name="path"/>, within the budget of
        /// <see cref="TryWait"/>. True once it is free (or missing), false when it is still held at
        /// the cap.
        /// </summary>
        internal static bool WaitUntilFree(string path, ref int localWaitedMs)
        {
            while (IsHeldByAnotherProgram(path))
            {
                if (!TryWait(ref localWaitedMs))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// True when <paramref name="path"/> exists but cannot be opened for reading for any
        /// reason (held, access denied, a cloud file whose provider is not running): its bytes may
        /// be whole, so a failed read of it proves nothing about them.
        /// </summary>
        internal static bool ExistsButCannotBeOpened(string path)
        {
            if (string.IsNullOrEmpty(path))
                return false;
            if (HeldByAnotherProgramForTesting != null && HeldByAnotherProgramForTesting(path))
                return true;
            if (!File.Exists(path))
                return false;
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                }
                return false;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (Exception)
            {
                return true;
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
