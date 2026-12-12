using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Funds or science the player could spend at any UT of the committed timeline: the
    /// running balance at that UT minus what later committed rows already hold back, floored
    /// at zero. It is the same number the stock widget's hover shows as available at the
    /// current UT, and what a rewind to that UT would leave spendable, because the committed
    /// future keeps its reservations across a rewind. The Timeline window's Funds and Science
    /// columns read it.
    ///
    /// <para>Built once per ledger recalculation from two inputs:</para>
    /// <list type="bullet">
    /// <item>the visible walk's running balance after every row up to the walk cutoff
    /// (exact, including stock's 0 clamp and the debt floor the walk applies), and</item>
    /// <item>the per-row deltas the projection counts (the same rows and deltas
    /// <c>RecalculationEngine.ProjectAvailability</c> reads: seed rows, synthetic deadline
    /// fails and live-only losses are left out).</item>
    /// </list>
    ///
    /// <para>At UT u, with S the running sum of counted deltas and B the balance:
    /// spendable(u) = max(0, B(u) + min(0, min over later rows k of S_k - S(u))).
    /// Before the cutoff B is the walk's own balance; after it B is the cutoff balance moved
    /// by the counted deltas since the cutoff. At the cutoff this is exactly the projection's
    /// availability. Pure: no KSP state.</para>
    /// </summary>
    internal sealed class SpendableCurve
    {
        /// <summary>One counted row of the projection: its UT and what it moves the pool by.</summary>
        internal struct DeltaRow
        {
            internal double UT;
            internal double Delta;
        }

        /// <summary>One point of the visible walk: the running balance after a row at UT.</summary>
        internal struct BalancePoint
        {
            internal double UT;
            internal double Balance;
        }

        private readonly double[] deltaUts;
        // prefix[k] = sum of deltas 0..k.
        private readonly double[] prefix;
        // suffixMin[k] = min of prefix[k..end]; suffixMin[count] = +infinity.
        private readonly double[] suffixMin;
        private readonly double[] walkUts;
        private readonly double[] walkBalances;
        private readonly double cutoffUT;
        private readonly double cutoffBalance;
        private readonly double cutoffPrefix;

        private SpendableCurve(
            double[] deltaUts, double[] prefix, double[] suffixMin,
            double[] walkUts, double[] walkBalances,
            double cutoffUT, double cutoffBalance, double cutoffPrefix)
        {
            this.deltaUts = deltaUts;
            this.prefix = prefix;
            this.suffixMin = suffixMin;
            this.walkUts = walkUts;
            this.walkBalances = walkBalances;
            this.cutoffUT = cutoffUT;
            this.cutoffBalance = cutoffBalance;
            this.cutoffPrefix = cutoffPrefix;
        }

        /// <summary>Counted rows the curve was built from (logging and tests).</summary>
        internal int DeltaRowCount => deltaUts.Length;

        /// <summary>Walk points the curve was built from (logging and tests).</summary>
        internal int WalkPointCount => walkUts.Length;

        /// <summary>
        /// Builds the curve. <paramref name="deltaRows"/> and <paramref name="walkPoints"/>
        /// must each be in non-decreasing UT order (the walk order); a row out of order is
        /// dropped rather than breaking the lookups. <paramref name="cutoffUT"/> is the walk's
        /// cutoff (positive infinity for a full walk); <paramref name="cutoffBalance"/> the
        /// walk's running balance at its end. Non-finite values are dropped.
        /// </summary>
        internal static SpendableCurve Build(
            IReadOnlyList<DeltaRow> deltaRows,
            IReadOnlyList<BalancePoint> walkPoints,
            double cutoffUT,
            double cutoffBalance)
        {
            var uts = new List<double>();
            var deltas = new List<double>();
            if (deltaRows != null)
            {
                double last = double.NegativeInfinity;
                for (int i = 0; i < deltaRows.Count; i++)
                {
                    DeltaRow r = deltaRows[i];
                    if (double.IsNaN(r.UT) || double.IsNaN(r.Delta) || double.IsInfinity(r.Delta))
                        continue;
                    if (r.UT < last)
                        continue;
                    last = r.UT;
                    uts.Add(r.UT);
                    deltas.Add(r.Delta);
                }
            }

            int n = uts.Count;
            var prefix = new double[n];
            double sum = 0.0;
            for (int i = 0; i < n; i++)
            {
                sum += deltas[i];
                prefix[i] = sum;
            }
            var suffixMin = new double[n + 1];
            suffixMin[n] = double.PositiveInfinity;
            for (int i = n - 1; i >= 0; i--)
                suffixMin[i] = Math.Min(prefix[i], suffixMin[i + 1]);

            var wUts = new List<double>();
            var wBal = new List<double>();
            if (walkPoints != null)
            {
                double last = double.NegativeInfinity;
                for (int i = 0; i < walkPoints.Count; i++)
                {
                    BalancePoint p = walkPoints[i];
                    if (double.IsNaN(p.UT) || double.IsNaN(p.Balance) || double.IsInfinity(p.Balance))
                        continue;
                    if (p.UT < last)
                        continue;
                    last = p.UT;
                    wUts.Add(p.UT);
                    wBal.Add(p.Balance);
                }
            }

            if (double.IsNaN(cutoffUT))
                cutoffUT = double.PositiveInfinity;
            if (double.IsNaN(cutoffBalance) || double.IsInfinity(cutoffBalance))
                cutoffBalance = wBal.Count > 0 ? wBal[wBal.Count - 1] : 0.0;

            double[] utArray = uts.ToArray();
            int cutoffIdx = LastIndexAtOrBefore(utArray, cutoffUT);
            double cutoffPrefix = cutoffIdx >= 0 ? prefix[cutoffIdx] : 0.0;

            return new SpendableCurve(utArray, prefix, suffixMin,
                wUts.ToArray(), wBal.ToArray(), cutoffUT, cutoffBalance, cutoffPrefix);
        }

        /// <summary>
        /// What the player could spend at <paramref name="ut"/>: the balance after every row
        /// at or before it, less the deepest dip the later counted rows take it to, floored
        /// at zero. NaN for a NaN UT.
        /// </summary>
        internal double SpendableAt(double ut)
        {
            if (double.IsNaN(ut))
                return double.NaN;

            int idx = LastIndexAtOrBefore(deltaUts, ut);
            double s = idx >= 0 ? prefix[idx] : 0.0;
            double laterMin = suffixMin[idx + 1];

            double balance;
            if (ut <= cutoffUT)
            {
                int w = LastIndexAtOrBefore(walkUts, ut);
                if (w >= 0)
                    balance = walkBalances[w];
                else if (walkBalances.Length > 0)
                    // Before the walk's first row: its balance less what the rows up to it
                    // moved (a seed moves the balance without a counted delta, so it stays).
                    balance = walkBalances[0] - PrefixAt(walkUts[0]) + s;
                else
                    balance = 0.0;
            }
            else
            {
                balance = cutoffBalance + (s - cutoffPrefix);
            }

            double dip = laterMin - s;
            double spendable = balance + (dip < 0.0 ? dip : 0.0);
            return spendable > 0.0 ? spendable : 0.0;
        }

        private double PrefixAt(double ut)
        {
            int i = LastIndexAtOrBefore(deltaUts, ut);
            return i >= 0 ? prefix[i] : 0.0;
        }

        /// <summary>Index of the last element &lt;= value in a sorted array, or -1.</summary>
        internal static int LastIndexAtOrBefore(double[] sortedUts, double value)
        {
            if (sortedUts == null || sortedUts.Length == 0 || double.IsNaN(value))
                return -1;
            int lo = 0, hi = sortedUts.Length - 1, found = -1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (sortedUts[mid] <= value)
                {
                    found = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return found;
        }
    }

    /// <summary>
    /// A pool module that keeps the <see cref="SpendableCurve"/> of its last visible walk
    /// (funds, science). The engine installs it after every <c>Recalculate</c>.
    /// </summary>
    internal interface ISpendableCurveModule
    {
        /// <summary>The curve of the last recalculation, or null before the first.</summary>
        SpendableCurve SpendableCurve { get; }

        /// <summary>Installs the curve of the walk that just ran.</summary>
        void SetSpendableCurve(SpendableCurve curve);
    }
}
