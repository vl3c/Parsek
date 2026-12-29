using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// One canopy in the seconds between its full-deploy event and its full drag. Both chute
    /// kinds report DEPLOYED at the event and grow the drag after it. Its unit is the
    /// caller's: stock chute drag, or a RealChute canopy's area (m^2).
    /// <list type="bullet">
    /// <item>Stock (<c>ModuleParachute.FixedUpdate</c>, KSP 1.12.5 decompiled): the drag is
    /// <c>Lerp(semiDeployedDrag, fullyDeployedDrag, animTime ^ deploymentCurve)</c>, the drag
    /// cube weights follow the same share, and <c>animTime</c> (persisted) is the opening
    /// clip's normalized time.</item>
    /// <item>RealChute (<c>Parachute.DragDeployment</c>): the area is
    /// <c>Lerp(start, full, exp(t - T) * t / T)</c>, t seconds into an opening of T seconds,
    /// so most of it comes in the last second or two.</item>
    /// <item>Ferram (<c>RealChuteFAR.DragDeployment</c>): the diameter grows evenly over the
    /// opening, the area with its square.</item>
    /// </list>
    /// Pure.
    /// </summary>
    internal struct ParachuteOpening
    {
        // The drag of the half open canopy the opening starts from, and of the full one.
        public double StartDrag;
        public double FullDrag;
        public double ElapsedSeconds;
        public double TotalSeconds;
        // Stock's deploymentCurve; 0 = RealChute's growth.
        public double StockCurve;
        // Ferram's growth: the canopy's diameter grows evenly over the opening.
        public bool EvenDiameter;

        public double RemainingSeconds => Math.Max(0.0, TotalSeconds - ElapsedSeconds);

        /// <summary>The canopy's drag <paramref name="seconds"/> from now, never below the
        /// half open canopy's (a low-deployed RealChute canopy starts from nothing, where the
        /// ship's own drag, which no sum here holds, decides its speed).</summary>
        public double DragIn(double seconds)
        {
            if (EvenDiameter)
                return EvenDiameterArea(StartDrag, FullDrag, (ElapsedSeconds + seconds) / TotalSeconds);
            double share = StockCurve > 0.0
                ? StockShare((ElapsedSeconds + seconds) / TotalSeconds, StockCurve)
                : RealChuteShare(ElapsedSeconds + seconds, TotalSeconds);
            return StartDrag + (FullDrag - StartDrag) * share;
        }

        internal static double StockShare(double animTime, double deploymentCurve)
        {
            if (!(animTime > 0.0)) return 0.0;
            return animTime >= 1.0 ? 1.0 : Math.Pow(animTime, deploymentCurve);
        }

        /// <summary>The area between two circles' whose diameter is <paramref name="t"/> of the
        /// way from one to the other.</summary>
        internal static double EvenDiameterArea(double startArea, double fullArea, double t)
        {
            t = !(t > 0.0) ? 0.0 : t >= 1.0 ? 1.0 : t;
            double root = Math.Sqrt(startArea) + (Math.Sqrt(fullArea) - Math.Sqrt(startArea)) * t;
            return root * root;
        }

        internal static double RealChuteShare(double seconds, double totalSeconds)
        {
            if (!(seconds > 0.0)) return 0.0;
            return seconds >= totalSeconds ? 1.0 : Math.Exp(seconds - totalSeconds) * (seconds / totalSeconds);
        }

        /// <summary>
        /// The summed drag of the open canopies over the seconds until the last of
        /// <paramref name="openings"/> is full: <paramref name="steps"/> + 1 values at even
        /// times, the first <paramref name="dragNow"/>. Null with <paramref name="seconds"/> 0
        /// when nothing is opening or the sum was not read.
        /// </summary>
        internal static double[] SampleSum(
            List<ParachuteOpening> openings, double dragNow, int steps, out double seconds)
        {
            seconds = 0.0;
            if (openings == null || openings.Count == 0 || steps < 1
                || double.IsNaN(dragNow) || double.IsInfinity(dragNow) || !(dragNow > 0.0))
                return null;
            for (int i = 0; i < openings.Count; i++)
                seconds = Math.Max(seconds, openings[i].RemainingSeconds);
            if (!(seconds > 0.0))
                return null;
            var sum = new double[steps + 1];
            for (int s = 0; s <= steps; s++)
            {
                sum[s] = dragNow;
                for (int i = 0; i < openings.Count; i++)
                    sum[s] += openings[i].DragIn(seconds * s / steps) - openings[i].DragIn(0.0);
            }
            return sum;
        }
    }
}
