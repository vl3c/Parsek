using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The stock system made larger by Sigma Dimensions, as a table for <see cref="LoopWorld.From"/>. The mod multiplies the numbers of
    /// a body's Kopernicus config and Kopernicus works the rest out, so the table does the same to <see cref="LoopWorld.StockTable"/>:
    ///
    /// <list type="bullet">
    /// <item><c>setDimensions.cfg</c>: the radius times <c>Resize</c> and the orbit times <c>Rescale</c>. The pull at the ground stays, so
    /// the gravity parameter grows with the square of the radius. The turn takes <c>dayLengthMultiplier</c> times as long, but for a body
    /// that keeps one face to its planet, which turns once in its new, longer way round.</item>
    /// <item><c>atmoScale.cfg</c> and <c>AtmosphereTopLayer.cs</c>: the air reaches <c>Atmosphere * atmoTopLayer</c> times as high.</item>
    /// <item>The sphere of influence is worked out from the orbit and the two pulls, so it grows as the orbit does.</item>
    /// </list>
    ///
    /// <para>The numbers of a scale are those of the add-on Rescale (<c>RESCALE_25/2.5xKSP.cfg</c>, <c>RESCALE_10/10xKSP.cfg</c>).</para>
    /// </summary>
    internal static class RescaledTable
    {
        internal sealed class Scale
        {
            internal double Resize, Rescale, Air, Day;
        }

        internal static readonly Scale TwoAndAHalf = new Scale { Resize = 2.5, Rescale = 2.5, Air = 1.1 * 1.181818182, Day = 1.25 };
        internal static readonly Scale Ten = new Scale { Resize = 10.0, Rescale = 10.0, Air = 1.25 * 1.44, Day = 2.0 };

        // Kerbin's config holds its solar day; stock takes the turn under the stars from it (CelestialBody.Start).
        private const double KerbinSolarDay = 21600.0;

        internal static LoopWorldBody[] Stock(Scale by)
        {
            LoopWorldBody[] rows = LoopWorld.StockTable();
            foreach (LoopWorldBody b in rows)
            {
                b.Radius *= by.Resize;
                b.Mu *= by.Resize * by.Resize;
                b.AtmosphereDepth *= by.Air;
                if (b.Parent != null)
                {
                    b.Sma *= by.Rescale;
                    b.Soi *= by.Rescale;
                }
            }
            Dictionary<string, LoopWorldBody> t = rows.ToDictionary(b => b.Name, StringComparer.Ordinal);
            foreach (LoopWorldBody b in rows)
                b.RotationPeriod = b.TidallyLocked ? OuterPlanetsTable.Period(b, t[b.Parent]) : b.RotationPeriod * by.Day;
            t["Kerbin"].RotationPeriod = SiderealDay(KerbinSolarDay * by.Day, t["Kerbin"], t["Sun"]);
            return rows;
        }

        /// <summary>Stock <c>CelestialBody.Start</c> with <c>solarRotationPeriod</c> set.</summary>
        internal static double SiderealDay(double solarDay, LoopWorldBody b, LoopWorldBody parent)
        {
            double year = OuterPlanetsTable.Period(b, parent);
            return solarDay * year / (year + solarDay);
        }

        internal static LoopWorld World(Scale by, double zupAngleDeg = 0.0) => LoopWorld.From(Stock(by), zupAngleDeg);
    }
}
