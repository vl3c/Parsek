using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The pure half of the fire reach measurement (lane GFR-1): which frames are timed in which
    /// order, and what one case's numbers come to. One case is a ghost count at one camera
    /// distance; its three modes are the same ghosts with no fire, with the 300 m reach (the rule
    /// until 2026-12-16) and with a trial reach that just covers the distance, so each distance
    /// tells what shipping that reach would cost, whatever the shipped constant says.
    /// </summary>
    internal static class GhostFireReachTiming
    {
        internal enum Mode { Off, Reach300, ReachFull }

        /// <summary>The reach before the near ghost range (m): stock's base reach.</summary>
        internal const float OldReach = GhostAeroFx.StockFxReachMin;

        /// <summary>Frames after a mode change that are not timed (the first one still carries the
        /// change; a depth map is built, the cameras switch).</summary>
        internal const int SettleFrames = 12;

        /// <summary>Frames timed per block.</summary>
        internal const int TimedFrames = 60;

        /// <summary>
        /// Out and back, twice, so a slow drift of the machine falls on every mode alike.
        /// </summary>
        internal static readonly Mode[] Order =
        {
            Mode.Off, Mode.Reach300, Mode.ReachFull, Mode.ReachFull, Mode.Reach300, Mode.Off,
            Mode.Off, Mode.Reach300, Mode.ReachFull, Mode.ReachFull, Mode.Reach300, Mode.Off,
        };

        /// <summary>The burning ghost counts and camera distances (m) the lane times.</summary>
        internal static readonly int[] BurningCounts = { 1, 4 };
        internal static readonly float[] Distances = { 250f, 550f, 1150f, 1650f, 2200f };

        /// <summary>The reach tried at this distance (m): 350, 650, 1250, 1750 and 2300. A ghost
        /// this far out is the dearest one that reach can draw.</summary>
        internal static float TrialReach(float distance) => distance + 100f;

        internal struct CaseResult
        {
            public int Burning;
            public float Distance, Reach;
            public double OffMs, Reach300Ms, ReachFullMs;
            public double OffP95, Reach300P95, ReachFullP95;
            public double Cpu300Ms, CpuFullMs;
            public int Drawn300, Glows300, DrawnFull, GlowsFull, Submeshes;
            public float FarClipFull;

            public double Fire300Ms => Reach300Ms - OffMs;
            public double FireFullMs => ReachFullMs - OffMs;
            /// <summary>What the longer reach adds over the old rule for the same ghosts.</summary>
            public double AddedMs => ReachFullMs - Reach300Ms;
        }

        /// <summary>The value at this quantile (0 to 1) of the samples; sorts them in place. NaN for none.</summary>
        internal static double Quantile(List<double> samples, double q)
        {
            if (samples == null || samples.Count == 0) return double.NaN;
            samples.Sort();
            double at = Math.Max(0.0, Math.Min(1.0, q)) * (samples.Count - 1);
            int lo = (int)at;
            int hi = Math.Min(lo + 1, samples.Count - 1);
            return samples[lo] + (samples[hi] - samples[lo]) * (at - lo);
        }

        internal static double Mean(List<double> samples)
        {
            if (samples == null || samples.Count == 0) return double.NaN;
            double sum = 0.0;
            for (int i = 0; i < samples.Count; i++) sum += samples[i];
            return sum / samples.Count;
        }

        /// <summary>One case as one log line; lane GFR-1 reads it.</summary>
        internal static string FormatCase(CaseResult r)
            => string.Format(CultureInfo.InvariantCulture,
                "Fire reach case: burning={0} dist={1:F0}m reach={19:F0}m offMs={2:F3} r300Ms={3:F3} fullMs={4:F3} " +
                "fire300Ms={5:F3} fireFullMs={6:F3} addedMs={7:F3} p95=({8:F3},{9:F3},{10:F3}) " +
                "cpu300Ms={11:F3} cpuFullMs={12:F3} r300=(drawn={13} glow={14}) full=(drawn={15} glow={16}) " +
                "drawCalls={17} farClip={18:F0}m",
                r.Burning, r.Distance, r.OffMs, r.Reach300Ms, r.ReachFullMs,
                r.Fire300Ms, r.FireFullMs, r.AddedMs, r.OffP95, r.Reach300P95, r.ReachFullP95,
                r.Cpu300Ms, r.CpuFullMs, r.Drawn300, r.Glows300, r.DrawnFull, r.GlowsFull,
                r.Submeshes, r.FarClipFull, r.Reach);
    }
}
