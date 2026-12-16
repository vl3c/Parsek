using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>The stretches of one ledger recalculation <see cref="RecalculationTiming"/> times.</summary>
    internal enum RecalculationPhase
    {
        /// <summary>Seeds, crew end states and the effective action list.</summary>
        Prepare = 0,
        /// <summary>The full-timeline shadow walk a cutoff walk needs (its log lines are suppressed).</summary>
        Project = 1,
        /// <summary>The walk that fills the live modules, its per-action lines included.</summary>
        Walk = 2,
        /// <summary>The slot limits and the post-walk reconciliation.</summary>
        Reconcile = 3,
        /// <summary>The crew reservations rebuilt from the whole ledger after a cutoff walk.</summary>
        Crew = 4,
        /// <summary>The KSP state patch, or the decision to defer it.</summary>
        Patch = 5,
        /// <summary>The committed science cache rebuild.</summary>
        Science = 6,
    }

    /// <summary>
    /// Wall-clock time of one <c>LedgerOrchestrator</c> recalculation, split by phase: each
    /// <see cref="Mark"/> charges the time since the previous mark to the named phase. One
    /// instance per recalculation; it reads the process timer only, so it costs nothing
    /// measurable and changes no result. The text is the tail of the
    /// <c>RecalculateAndPatch complete</c> line.
    /// </summary>
    internal sealed class RecalculationTiming
    {
        private const int PhaseCount = 7;
        private readonly long startTicks = Stopwatch.GetTimestamp();
        private readonly long[] phaseTicks = new long[PhaseCount];
        private long lastTicks;

        internal RecalculationTiming()
        {
            lastTicks = startTicks;
        }

        internal void Mark(RecalculationPhase phase)
        {
            long now = Stopwatch.GetTimestamp();
            phaseTicks[(int)phase] += now - lastTicks;
            lastTicks = now;
        }

        internal double PhaseMilliseconds(RecalculationPhase phase)
        {
            return ToMilliseconds(phaseTicks[(int)phase]);
        }

        /// <summary>From construction to the last mark.</summary>
        internal double TotalMilliseconds => ToMilliseconds(lastTicks - startTicks);

        /// <summary><c> in 75.3 ms (prepare=0.1 project=20.0 walk=28.1 ...)</c>, invariant.</summary>
        internal string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                " in {0:F1} ms (prepare={1:F1} project={2:F1} walk={3:F1} reconcile={4:F1} crew={5:F1} patch={6:F1} science={7:F1})",
                TotalMilliseconds,
                PhaseMilliseconds(RecalculationPhase.Prepare),
                PhaseMilliseconds(RecalculationPhase.Project),
                PhaseMilliseconds(RecalculationPhase.Walk),
                PhaseMilliseconds(RecalculationPhase.Reconcile),
                PhaseMilliseconds(RecalculationPhase.Crew),
                PhaseMilliseconds(RecalculationPhase.Patch),
                PhaseMilliseconds(RecalculationPhase.Science));
        }

        private static double ToMilliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    }
}
