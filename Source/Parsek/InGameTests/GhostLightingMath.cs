using System;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The pure half of the ghost lighting check (<see cref="GhostLightingInGameTests"/>):
    /// which pixels of a render belong to the object, how bright they are, and whether a
    /// ghost's brightness matches the real vessel's under the same scene lighting.
    /// </summary>
    internal static class GhostLightingMath
    {
        /// <summary>
        /// A pixel belongs to the object when its colour rendered over a black clear and over
        /// a white clear differ by at most this much on every channel (an opaque surface hides
        /// the clear; an empty pixel shows it, a difference of 255).
        /// </summary>
        internal const int CoverTolerance = 12;

        /// <summary>A render with fewer covered pixels than this measures nothing.</summary>
        internal const int MinCoveredPixels = 50;

        /// <summary>The sun counts as up when the dot of the local up and the sun direction
        /// is above this (about 17 degrees above the horizon).</summary>
        internal const double DayDot = 0.3;

        /// <summary>The sun counts as down when that dot is below this (about 17 degrees under
        /// the horizon, past the stock sunlight fade at every altitude).</summary>
        internal const double NightDot = -0.3;

        /// <summary>The ghost may be this much brighter or darker than the real vessel
        /// (a ratio), plus <see cref="AbsoluteSlack"/> for dark renders.</summary>
        internal const double RatioLow = 0.8;
        internal const double RatioHigh = 1.25;

        /// <summary>Slack in mean luma, on the 0..255 scale.</summary>
        internal const double AbsoluteSlack = 4.0;

        /// <summary>Rec. 709 luma of an 8-bit colour, 0..255.</summary>
        internal static double Luma(byte r, byte g, byte b)
            => 0.2126 * r + 0.7152 * g + 0.0722 * b;

        /// <summary>
        /// Mean luma of the object's pixels, from two RGBA renders of the same view (over a
        /// black and over a white clear). False when the buffers do not match or too few
        /// pixels are covered.
        /// </summary>
        internal static bool TryMeasure(byte[] overBlack, byte[] overWhite, out int covered, out double meanLuma)
        {
            covered = 0;
            meanLuma = 0.0;
            if (overBlack == null || overWhite == null || overBlack.Length != overWhite.Length
                || overBlack.Length % 4 != 0)
                return false;
            double sum = 0.0;
            for (int i = 0; i < overBlack.Length; i += 4)
            {
                if (Math.Abs(overBlack[i] - overWhite[i]) > CoverTolerance) continue;
                if (Math.Abs(overBlack[i + 1] - overWhite[i + 1]) > CoverTolerance) continue;
                if (Math.Abs(overBlack[i + 2] - overWhite[i + 2]) > CoverTolerance) continue;
                covered++;
                sum += Luma(overBlack[i], overBlack[i + 1], overBlack[i + 2]);
            }
            if (covered < MinCoveredPixels) return false;
            meanLuma = sum / covered;
            return true;
        }

        /// <summary>Whether the ghost's mean luma matches the real vessel's.</summary>
        internal static bool Matches(double realLuma, double ghostLuma)
        {
            if (double.IsNaN(realLuma) || double.IsNaN(ghostLuma)) return false;
            return ghostLuma <= realLuma * RatioHigh + AbsoluteSlack
                && ghostLuma >= realLuma * RatioLow - AbsoluteSlack;
        }

        internal static bool IsDay(double sunDot) => sunDot > DayDot;

        internal static bool IsNight(double sunDot) => sunDot < NightDot;
    }
}
