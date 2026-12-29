using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The planets of JNSQ, a rebuilt system about 2.7 times the size of stock's, as a table for <see cref="LoopWorld.From"/>. It throws
    /// stock's bodies away and makes its own, 17 of them under stock names.
    ///
    /// <para>Every number is the config's own (<c>GameData/JNSQ/JNSQ_Bodies/*.cfg</c>, https://github.com/Galileo88/JNSQ, version 0.10.2):
    /// the ones for a game without Principia, and Kerbin's start angle with <c>OffsetTime.cfg</c> applied. Mean anomalies in degrees
    /// (<c>meanAnomalyAtEpochD</c>) are written with <c>Deg</c>. What no config writes is worked out as <see cref="OuterPlanetsTable"/>
    /// says; Minmus keeps the turn of its template. (The unreleased configs after 0.10.2 call Jool <c>Jool2</c>; the numbers are the same.)</para>
    /// </summary>
    internal static class JnsqTable
    {
        private const double Deg = Math.PI / 180.0;

        internal static LoopWorldBody[] Bodies()
        {
            var table = new Dictionary<string, LoopWorldBody>(StringComparer.Ordinal);
            var order = new List<LoopWorldBody>();

            void Put(LoopWorldBody b)
            {
                table.Add(b.Name, b);
                order.Add(b);
            }

            void Add(string name, string parent, double sma, double ecc, double inc, double lan, double argPe, double anomaly,
                double radius, double gee, double startAngle, double turnSeconds, double air = 0.0)
            {
                var b = new LoopWorldBody
                {
                    Name = name, Parent = parent, Sma = sma, Ecc = ecc, IncDeg = inc, LanDeg = lan, ArgPeDeg = argPe, MeanAnomalyAtEpoch = anomaly,
                    Radius = radius, Mu = gee * OuterPlanetsTable.OneG * radius * radius, InitialRotationDeg = startAngle,
                    AtmosphereDepth = air, RotationPeriod = turnSeconds, TidallyLocked = turnSeconds == 0.0,
                };
                b.Soi = OuterPlanetsTable.Sphere(b, table[parent]);
                if (b.TidallyLocked) b.RotationPeriod = OuterPlanetsTable.Period(b, table[parent]);
                if (name == "Kerbin") b.RotationPeriod = RescaledTable.SiderealDay(turnSeconds, b, table[parent]);
                Put(b);
            }

            Put(new LoopWorldBody
            {
                Name = "Sun", Radius = 175750000, Mu = 27.7 * OuterPlanetsTable.OneG * 175750000.0 * 175750000.0, RotationPeriod = 1080000,
                AtmosphereDepth = 800000, Soi = double.PositiveInfinity,
            });
            Add("Moho", "Sun", 14522400000, 0.2, 7, 70, 15, 0, 650000, 0.29, 265, 2530758.15664);
            Add("Eve", "Sun", 27131000000, 0.01, 2.1, 15, 45, 5.7, 2050000, 1.4, 0, 81000, 60000);
            Add("Gilly", "Eve", 86920000, 0.55, 12, 80, 10, 0, 30000, 0.0075, 270, 0.0);
            Add("Kerbin", "Sun", 37525647898.4324, 0.02, 0, 0, 0, 0, 1600000, 1, 180, 43200, 80000);
            Add("Mun", "Kerbin", 90960000, 0.005, 0.5, 45, 165, 0, 400000, 0.145, 30, 0.0);
            Add("Minmus", "Kerbin", 146970000, 0.03, 6, 75, 315, 30 * Deg, 160000, 0.05, 240, 32400);
            Add("Duna", "Sun", 57189100000, 0.051, 0.06, 135.5, 345, 0.9, 800000, 0.34, 0, 50400, 70000);
            Add("Ike", "Duna", 36680000, 0.03, 0.2, 90, 345, 180 * Deg, 210000, 0.06, 75, 0.0);
            Add("Edna", "Sun", 94080000000, 0.07, 3, 30, 310, 0, 260000, 0.08, 0, 10800);
            Add("Dak", "Edna", 4770000, 0.01, 10, 120, 90, 0, 20000, 0.008, 30, 0.0);
            Add("Dres", "Sun", 112687000000, 0.145, 5, 280, 90, 3.9, 360000, 0.12, 0, 16200);
            Add("Jool", "Sun", 189765000000, 0.05, 1.304, 52, 30, 0.6, 14000000, 1.04, 0, 19800, 500000);
            Add("Laythe", "Jool", 87640000, 0.01, 0.2, 120, 120, 180 * Deg, 1100000, 0.58, 240, 0.0, 75000);
            Add("Vall", "Jool", 160230000, 0.03, 0.3, 90, 270, 180 * Deg, 550000, 0.18, 0, 0.0);
            Add("Tylo", "Jool", 292950000, 0.01, 0.1, 150, 285, 270 * Deg, 900000, 0.32, 165, 0.0, 85000);
            Add("Bop", "Jool", 582970000, 0.235, 15, 10, 25, 270 * Deg, 190000, 0.05, 125, 0.0);
            Add("Pol", "Jool", 739460000, 0.17085, 4.25, 2, 15, 1.8, 130000, 0.03, 0, 18000);
            Add("Lindor", "Sun", 359571000000, 0.03, 1.7, 80, 75, 3.3, 8000000, 0.94, 0, 25200, 420000);
            Add("Krel", "Lindor", 58600000, 0.02, 1.5, 60, 180, 0, 150000, 0.03, 60, 0.0);
            Add("Aden", "Lindor", 107140000, 0.01, 0.25, 120, 30, 270 * Deg, 300000, 0.07, 240, 0.0);
            Add("Huygen", "Lindor", 187500000, 0.025, 0.75, 150, 60, 90 * Deg, 670000, 0.15, 120, 0.0, 180000);
            Add("Riga", "Lindor", 309380000, 0.03, 0.5, 90, 105, 180 * Deg, 750000, 0.18, 195, 0.0, 90000);
            Add("Talos", "Lindor", 575680000, 0.04, 1, 180, 285, 90 * Deg, 500000, 0.11, 15, 0.0);
            Add("Eeloo", "Sun", 471171300000, 0.26, 6.15, 50, 260, 3.54, 600000, 0.15, 0, 28800, 75000);
            Add("Celes", "Eeloo", 31800000, 0.05, 10, 100, 270, 0, 200000, 0.04, 190, 0.0);
            Add("Tam", "Eeloo", 64670000, 0.025, 9.5, 105, 210, 180 * Deg, 10000, 0.0035, 315, 0.0);
            Add("Hamek", "Sun", 527129000000, 0.1, 4, 165, 175, 4.7, 450000, 0.1, 0, 14400);
            Add("Nara", "Sun", 1712000000000, 0.35, 20, 90, 150, 2.5, 3600000, 1, 0, 43200, 170000);
            Add("Amos", "Nara", 55880000, 0.01, 0.5, 180, 345, 180 * Deg, 320000, 0.06, 165, 0.0);
            Add("Enon", "Nara", 125980000, 0.015, 0.2, 270, 0, 180 * Deg, 700000, 0.15, 270, 0.0);
            Add("Prax", "Nara", 751900000, 0.4, 17, 95, 100, 0, 110000, 0.02, 0, 21600);
            return order.ToArray();
        }

        /// <summary>The bodies in the order the game numbers them, which a save's ORBIT REF names. No config writes the numbers. Kopernicus
        /// 257 (<c>Loader.AssignFlightGlobalsIndices</c>) gives a body the number of the stock body it is made from; the first to come keeps
        /// it, going down from the Sun with the nearest first, and all others are counted on after the last. Each stock name is made
        /// from its own namesake and comes first.</summary>
        internal static LoopWorldBody[] InGameOrder()
        {
            LoopWorldBody[] all = Bodies();
            var order = new List<LoopWorldBody>();
            for (int i = 0; i < StockBodies; i++)
                order.Add(all.Single(b => b.Name == OuterPlanetsTable.StockName(i)));
            void Below(string parent)
            {
                foreach (LoopWorldBody b in all.Where(b => b.Parent == parent).OrderBy(b => b.Sma * (1.0 + b.Ecc)))
                {
                    if (!order.Contains(b)) order.Add(b);
                    Below(b.Name);
                }
            }
            Below("Sun");
            return order.ToArray();
        }

        private const int StockBodies = 17;

        internal static int GameNumber(string body)
        {
            int n = Array.FindIndex(InGameOrder(), b => b.Name == body);
            return n >= 0 ? n : throw new ArgumentException("the game has no number for " + body);
        }

        internal static LoopWorld World(double zupAngleDeg = 0.0) => LoopWorld.From(InGameOrder(), zupAngleDeg); // a save names a station's body by its number
    }
}
