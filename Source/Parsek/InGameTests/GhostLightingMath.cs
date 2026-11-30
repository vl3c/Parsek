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

        /// <summary>
        /// Mean luma of <paramref name="image"/> over the pixels a mask pair (the object over a
        /// black and over a white clear, same size) marks as covered. Measures a screen capture
        /// (the frame as the player sees it, every camera and post effect included) over the
        /// object's own silhouette.
        /// </summary>
        internal static bool TryMeasureMasked(byte[] maskOverBlack, byte[] maskOverWhite, byte[] image,
            out int covered, out double meanLuma)
        {
            covered = 0;
            meanLuma = 0.0;
            if (maskOverBlack == null || maskOverWhite == null || image == null
                || maskOverBlack.Length != maskOverWhite.Length || image.Length != maskOverBlack.Length
                || image.Length % 4 != 0)
                return false;
            double sum = 0.0;
            for (int i = 0; i < image.Length; i += 4)
            {
                if (Math.Abs(maskOverBlack[i] - maskOverWhite[i]) > CoverTolerance) continue;
                if (Math.Abs(maskOverBlack[i + 1] - maskOverWhite[i + 1]) > CoverTolerance) continue;
                if (Math.Abs(maskOverBlack[i + 2] - maskOverWhite[i + 2]) > CoverTolerance) continue;
                covered++;
                sum += Luma(image[i], image[i + 1], image[i + 2]);
            }
            if (covered < MinCoveredPixels) return false;
            meanLuma = sum / covered;
            return true;
        }

        /// <summary>Under this mean luma a silhouette counts as dark whatever is behind it.</summary>
        internal const double DarkLuma = 20.0;

        /// <summary>
        /// Whether a screen silhouette shows the vessel: it reads differently with the vessel
        /// gone, or it is dark (a dark vessel against black space reads like the space behind
        /// it, and that is a real reading). A bright silhouette that reads the same with the
        /// vessel gone is something else on screen over it (a popup, the HUD).
        /// </summary>
        internal static bool SilhouetteVisible(double withVesselLuma, double emptyLuma)
        {
            if (double.IsNaN(withVesselLuma) || double.IsNaN(emptyLuma)) return false;
            return Math.Abs(withVesselLuma - emptyLuma) > AbsoluteSlack || withVesselLuma <= DarkLuma;
        }

        /// <summary>Whether the ghost's mean luma matches the real vessel's.</summary>
        internal static bool Matches(double realLuma, double ghostLuma)
        {
            if (double.IsNaN(realLuma) || double.IsNaN(ghostLuma)) return false;
            return ghostLuma <= realLuma * RatioHigh + AbsoluteSlack
                && ghostLuma >= realLuma * RatioLow - AbsoluteSlack;
        }

        /// <summary>Extra margin past the stock fade end, in dot units.</summary>
        internal const double ShadowMargin = 0.15;

        internal static bool IsDay(double sunDot) => sunDot > DayDot;

        internal static bool IsNight(double sunDot) => sunDot < NightDot;

        internal static bool IsNight(double sunDot, double nightDot) => sunDot < nightDot;

        /// <summary>
        /// The sun-dot under which a vessel at <paramref name="altitude"/> over a body of
        /// <paramref name="radius"/> is in the body's shadow with margin: stock's
        /// <c>Sun.LateUpdate</c> puts the horizon at <c>-sin(acos(R / (R + h)))</c> and fades
        /// the light out a little past it, so this is that horizon minus
        /// <see cref="ShadowMargin"/>, and never shallower than <see cref="NightDot"/>.
        /// </summary>
        internal static double NightDotFor(double radius, double altitude)
        {
            if (!(radius > 0.0)) return NightDot;
            double h = Math.Max(0.0, altitude);
            double c = radius / (radius + h);
            double horizon = -Math.Sqrt(Math.Max(0.0, 1.0 - c * c));
            return Math.Min(NightDot, horizon - ShadowMargin);
        }
    }
}
