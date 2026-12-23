using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek.InGameTests.Spikes
{
    // R0 spike branch only. One question of the plan = one CHECK line plus one row of
    // parsek-spike/<Sx>/checks.csv. spikes/r0/S4/summarize_checks.py reads both.
    //
    // A FAIL answers the question ("no, not within the limit"); it never fails the in-game
    // test, so the lane carries on and the later questions still get an answer. An in-game
    // test fails only when it could not measure (NOT-MEASURED).

    internal enum SpikeVerdict { Pass, Fail, Info, NotMeasured }

    internal static class SpikeCheck
    {
        internal static readonly string[] Header =
            { "session", "seq", "spike", "label", "scene", "check", "verdict", "measured", "limit", "note" };

        private static int seq;

        /// <summary>Process stamp of every row (UTC), so two processes' rows stay apart.</summary>
        internal static readonly string Session =
            DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

        internal static string VerdictText(SpikeVerdict v)
        {
            switch (v)
            {
                case SpikeVerdict.Pass: return "PASS";
                case SpikeVerdict.Fail: return "FAIL";
                case SpikeVerdict.Info: return "INFO";
                default: return "NOT-MEASURED";
            }
        }

        /// <summary>The log body: "CHECK name PASS label=site1 measured=[..] limit=[..] note=[..]".</summary>
        internal static string FormatLine(string name, SpikeVerdict verdict, string label, string measured,
            string limit, string note)
            => "CHECK " + name + " " + VerdictText(verdict) + " label=" + (label ?? "")
               + " measured=[" + OneLine(measured) + "] limit=[" + OneLine(limit) + "]"
               + (string.IsNullOrEmpty(note) ? "" : " note=[" + OneLine(note) + "]");

        internal static string OneLine(string s)
            => string.IsNullOrEmpty(s) ? "" : s.Replace("\r", " ").Replace("\n", " ");

        /// <summary>measured &lt;= limit; NaN is NOT-MEASURED, never a pass.</summary>
        internal static SpikeVerdict AtMost(double measured, double limit)
            => double.IsNaN(measured) ? SpikeVerdict.NotMeasured
                : measured <= limit ? SpikeVerdict.Pass : SpikeVerdict.Fail;

        internal static string N(double d, string format = "0.###")
            => d.ToString(format, CultureInfo.InvariantCulture);

        internal static string F(string format, params object[] args)
            => string.Format(CultureInfo.InvariantCulture, format, args);

        // ---- live writers ----

        internal static SpikeVerdict Limit(string spike, string label, string name, double measured, double limit,
            string unit, string note = null)
            => Write(spike, label, name, AtMost(measured, limit), N(measured) + unit, "<= " + N(limit) + unit, note);

        internal static SpikeVerdict That(string spike, string label, string name, bool pass, string measured,
            string limit, string note = null)
            => Write(spike, label, name, pass ? SpikeVerdict.Pass : SpikeVerdict.Fail, measured, limit, note);

        internal static void Info(string spike, string label, string name, string measured, string note = null)
            => Write(spike, label, name, SpikeVerdict.Info, measured, "", note);

        internal static void NotMeasured(string spike, string label, string name, string why)
            => Write(spike, label, name, SpikeVerdict.NotMeasured, "", "", why);

        internal static SpikeVerdict Write(string spike, string label, string name, SpikeVerdict verdict,
            string measured, string limit, string note)
        {
            seq++;
            string tag = SpikeArming.SpikeTag(spike);
            string line = FormatLine(name, verdict, label, measured, limit, note);
            if (verdict == SpikeVerdict.Pass || verdict == SpikeVerdict.Info) ParsekLog.Info(tag, line);
            else ParsekLog.Warn(tag, line);
            try
            {
                SpikeCsv.AppendRow(spike, "checks", Header, Session, seq, spike, label, SceneName(), name,
                    VerdictText(verdict), OneLine(measured), OneLine(limit), OneLine(note));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(tag, "checks.csv write failed: " + ex.GetType().Name + ": " + ex.Message);
            }
            return verdict;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string SceneName() => HighLogic.LoadedScene.ToString();

        /// <summary>Bit-for-bit comparison of two sample lists: how many differ, and the largest gap.</summary>
        internal static int CountBitDifferences(IList<double> a, IList<double> b, out double maxGap)
        {
            maxGap = 0.0;
            if (a == null || b == null || a.Count != b.Count)
            {
                maxGap = double.NaN;
                return -1;
            }
            int n = 0;
            for (int i = 0; i < a.Count; i++)
            {
                if (BitConverter.DoubleToInt64Bits(a[i]) == BitConverter.DoubleToInt64Bits(b[i])) continue;
                n++;
                double gap = Math.Abs(a[i] - b[i]);
                if (double.IsNaN(gap) || gap > maxGap) maxGap = gap;
            }
            return n;
        }

        internal static double Percentile(IList<double> values, double p)
        {
            if (values == null || values.Count == 0) return double.NaN;
            var sorted = new List<double>(values);
            sorted.Sort();
            double pos = p * (sorted.Count - 1);
            int lo = (int)Math.Floor(pos), hi = (int)Math.Ceiling(pos);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
        }

        internal static double Mean(IList<double> values)
        {
            if (values == null || values.Count == 0) return double.NaN;
            double s = 0;
            foreach (double v in values) s += v;
            return s / values.Count;
        }
    }
}
