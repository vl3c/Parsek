using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// MAX-PROGRESSION-RECALC-STORM: the live-event recalculations the ledger doors put off by
    /// one frame, run once per frame instead of once per row.
    ///
    /// <para>
    /// A door whose row stock has not paid yet (a progress node, a hire, a part purchase, a
    /// strategy conversion, live-only income) asks for its recalculation on the next frame. Every
    /// row of one stock call queues its own request, and all of them run back to back in that next
    /// frame. The first walks the ledger with every row in it; the ones after it would walk the
    /// same ledger to the same cutoff and patch the same values. The debug menu's Max
    /// Progression queued 1176 of them.
    /// </para>
    ///
    /// <para>
    /// A request is answered by the walk before it only when that walk was itself a deferred
    /// request in the same frame, ran to its end, no other walk has started since, the cutoff is
    /// the same, and neither the ledger nor the recordings changed since the moment BEFORE that
    /// walk. A walk that itself filed a row (a pool adjustment) is therefore followed by one more,
    /// as it was. Everything else walks. A frame that cannot be read answers nothing.
    /// </para>
    ///
    /// <para>The caller passes in the walk and the versions, so this type names no ledger type
    /// and stays out of the orchestrator's dependency cycle.</para>
    /// </summary>
    internal static class DeferredLiveRecalc
    {
        private const string Tag = "LedgerOrchestrator";
        private const int UnreadableFrame = int.MinValue;

        private static int walksStarted;

        // The last deferred walk that finished; answeredFrame is UnreadableFrame when none has.
        private static int answeredFrame = UnreadableFrame;
        private static double answeredCutoffUT;
        private static int answeredWalkNumber;
        private static int answeredLedgerVersion;
        private static int answeredRecordingsVersion;

        /// <summary>Test seam for the frame number. Cleared by <see cref="ResetForTesting"/>.</summary>
        internal static Func<int> FrameForTesting;

        /// <summary>Called at the top of every recalculation walk, deferred or not.</summary>
        internal static void NoteWalkStarted()
        {
            unchecked { walksStarted++; }
        }

        /// <summary>
        /// Runs one deferred live-event recalculation through <paramref name="walk"/> (cutoff UT,
        /// reason), unless the deferred walk just before it already gave this answer. The versions
        /// are the ledger's and the recordings' StateVersion now, before the walk. Returns true
        /// when it walked. A walk that throws throws through here and answers nothing.
        /// </summary>
        internal static bool Run(double cutoffUT, string reason, int ledgerVersion, int recordingsVersion,
            Action<double, string> walk)
        {
            int frame = ReadFrame();
            if (frame != UnreadableFrame
                && frame == answeredFrame
                && cutoffUT.Equals(answeredCutoffUT)
                && walksStarted == answeredWalkNumber
                && ledgerVersion == answeredLedgerVersion
                && recordingsVersion == answeredRecordingsVersion)
            {
                ParsekLog.VerboseRateLimited(Tag, "deferred-live-recalc-answered",
                    string.Format(CultureInfo.InvariantCulture,
                        "Deferred live-event recalc skipped: reason={0} cutoffUT={1} frame={2} - the " +
                        "deferred walk just before it read the same ledger to the same cutoff",
                        reason ?? "(none)", cutoffUT.ToString("R", CultureInfo.InvariantCulture), frame));
                return false;
            }

            answeredFrame = UnreadableFrame;
            int startedBefore = walksStarted;
            walk(cutoffUT, reason);
            // Nothing walked: an open LiveRecalcBatch holds the request until it closes.
            if (walksStarted == startedBefore)
                return true;

            answeredFrame = frame;
            answeredCutoffUT = cutoffUT;
            answeredWalkNumber = walksStarted;
            answeredLedgerVersion = ledgerVersion;
            answeredRecordingsVersion = recordingsVersion;
            return true;
        }

        private static int ReadFrame()
        {
            var seam = FrameForTesting;
            if (seam != null)
                return seam();
            try
            {
                return ReadFrameCore();
            }
            catch (Exception)
            {
                return UnreadableFrame;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCore()
        {
            return UnityEngine.Time.frameCount;
        }

        internal static void ResetForTesting()
        {
            walksStarted = 0;
            answeredFrame = UnreadableFrame;
            answeredCutoffUT = 0.0;
            answeredWalkNumber = 0;
            answeredLedgerVersion = 0;
            answeredRecordingsVersion = 0;
            FrameForTesting = null;
        }
    }
}
