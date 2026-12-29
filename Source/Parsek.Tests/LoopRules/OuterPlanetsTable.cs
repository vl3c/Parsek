using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The stock system with Outer Planets Mod in it, as a table for <see cref="LoopWorld.From"/>.
    ///
    /// <para>Every number a body's config writes is the config's own: OPM 2.2.12, the version
    /// <c>harness/provision/pins.toml</c> pins, <c>GameData/OPM/KopernicusConfigs/**.cfg</c> (2.2.11 has the same bodies).
    /// No config writes a mass, and only Hale's and Ovok's write a sphere, so the rest is worked out as the game does.
    /// Gravity: Kopernicus <c>PropertiesLoader.GeeAslToOthers</c>, <c>geeASL * 9.80665 * Radius^2</c>, which stock
    /// <c>CelestialBody.SetupConstants</c> repeats. Sphere: stock <c>CelestialBody.Start</c>,
    /// <c>semiMajorAxis * (Mass / parent Mass)^0.4</c>, and a sphere from the config put back over it by Kopernicus
    /// <c>Injector.PostSpawnFixups</c>. Kopernicus' own <c>OrbitLoader.FinalizeOrbit</c>, which would count a moon's mass in
    /// its orbit period, runs only for a body with <c>finalizeOrbit</c>, and no OPM config has it.</para>
    ///
    /// <para>What a config leaves out stays its template's: the start angle of the bodies made from Moho (190), Laythe (90),
    /// Gilly (5). Eeloo is stock's own, edited: it keeps all but its orbit and becomes tidally locked.</para>
    /// </summary>
    internal static class OuterPlanetsTable
    {
        /// <summary>Stock <c>PhysicsGlobals.GravitationalAcceleration</c>.</summary>
        internal const double OneG = 9.80665;

        internal static LoopWorldBody[] StockAndOuterPlanets()
        {
            var table = LoopWorld.StockTable().Where(b => b.Name != "Eeloo").ToDictionary(b => b.Name, StringComparer.Ordinal);
            LoopWorldBody eeloo = LoopWorld.StockTable().Single(b => b.Name == "Eeloo");

            void Add(string name, string parent, double sma, double ecc, double inc, double lan, double argPe, double anomaly, double epoch,
                double radius, double gee, double startAngle, double turnSeconds = 0.0, double air = 0.0, double sphere = 0.0)
                => Put(new LoopWorldBody
                {
                    Name = name, Parent = parent, Sma = sma, Ecc = ecc, IncDeg = inc, LanDeg = lan, ArgPeDeg = argPe,
                    MeanAnomalyAtEpoch = anomaly, Epoch = epoch, Radius = radius, Mu = gee * OneG * radius * radius, InitialRotationDeg = startAngle,
                    AtmosphereDepth = air, Soi = sphere, RotationPeriod = turnSeconds, TidallyLocked = turnSeconds == 0.0,
                });

            void Put(LoopWorldBody b)
            {
                if (b.Soi == 0.0) b.Soi = Sphere(b, table[b.Parent]);
                // Stock turns only a body whose rotation period is not 0, and then a locked one with its orbit.
                if (b.TidallyLocked) b.RotationPeriod = Period(b, table[b.Parent]);
                table.Add(b.Name, b);
            }

            Add("Sarnus", "Sun", 125798522368, 0.0534, 2.02, 184, 0, 2.88114666938782, 359.279999999964, 5300000, 0.298, 0, 28500, 580000);
            Add("Hale", "Sarnus", 10488231, 0, 1, 55, 0, 0, 0, 6000, 0.0023, 5, sphere: 41000);
            Add("Ovok", "Sarnus", 12169413, 0.01, 1.5, 55, 0, 1.72, 751.7, 26000, 0.002, 230, sphere: 94000);
            eeloo.Parent = "Sarnus";
            eeloo.Sma = 19105978;
            eeloo.Ecc = 0.0034;
            eeloo.IncDeg = 2.3;
            eeloo.LanDeg = 55;
            eeloo.Soi = 0.0;
            eeloo.TidallyLocked = true;
            Put(eeloo);
            Add("Slate", "Sarnus", 42592946, 0.04, 2.3, 55, 0, 1.1, 1343.91, 540000, 0.692, 190);
            Add("Tekto", "Sarnus", 97355304, 0.028, 9.4, 55, 0, 2.1, 1275.12, 280000, 0.2503, 90, air: 95000);
            Add("Urlum", "Sun", 254317012787, 0.045214674, 0.64, 61, 0, 5.59607362747192, 422.539999999906, 2177000, 0.257, 0, 41000, 325000);
            Add("Polta", "Urlum", 11727895, 0.0015, 2.45, 40, 60, 1.5209, 878.1399, 220000, 0.19, 190);
            Add("Priax", "Urlum", 11727895, 0.0015, 2.5, 40, 0, 1.5209, 878.1399, 74000, 0.063, 30);
            Add("Wal", "Urlum", 67553668, 0.023, 1.9, 40, 0, 2.9615, 1078.179, 370000, 0.37, 190);
            Add("Tal", "Wal", 3109163, 0, 1.9, 40, 0, 0, 1179.579, 22000, 0.045, 0);
            Add("Neidon", "Sun", 409355191706, 0.0127567, 1.27, 259, 0, 2.27167344093323, 99.6799999999973, 2145000, 0.314, 0, 40250, 260000);
            Add("Thatmo", "Neidon", 32300895, 0.00043, 161.1, 66, 0, 2.04731106758118, 1953406.32967385, 286000, 0.232, 0, air: 35000);
            Add("Nissee", "Neidon", 487743514, 0.72, 29.56, 66, 0, 2.04731106758118, 1953406.32967385, 30000, 0.045, 0, 27924.8723);
            Add("Plock", "Sun", 535833706086, 0.26, 6.15, 260, 50, 0, 213, 189000, 0.148, 190, 106309.606989054);
            Add("Karen", "Plock", 2457800, 0, 0, 260, 50, 0, 213, 85050, 0.066, 190);
            return GameOrder.Select(n => table[n]).ToArray();
        }

        // The bodies in the order the game numbers them (`flightGlobalsIndex`), which a save's ORBIT REF names: the 17 of stock
        // first, as in stock. No config writes the numbers; lane FFL-4 printed them on the install (`2026-12-24_0723`), and
        // it pins the number of a body where a forged save stands a station.
        private static readonly string[] GameOrder =
        {
            "Sun", "Kerbin", "Mun", "Minmus", "Moho", "Eve", "Duna", "Ike", "Jool", "Laythe", "Vall", "Bop", "Tylo", "Gilly", "Pol", "Dres",
            "Eeloo", "Sarnus", "Hale", "Ovok", "Slate", "Tekto", "Urlum", "Polta", "Priax", "Wal", "Tal", "Neidon", "Thatmo", "Nissee", "Plock", "Karen",
        };

        /// <summary>The body the game gives a number below 17 without the mod.</summary>
        internal static string StockName(int number) => GameOrder[number];

        /// <summary>The number the game gives a body, of stock or of the mod.</summary>
        internal static int GameNumber(string body)
        {
            int n = Array.IndexOf(GameOrder, body);
            return n >= 0 ? n : throw new ArgumentException("the game has no number for " + body);
        }

        /// <summary>The bodies the mod adds or moves.</summary>
        internal static readonly string[] Names =
        {
            "Sarnus", "Hale", "Ovok", "Eeloo", "Slate", "Tekto", "Urlum", "Polta", "Priax", "Wal", "Tal", "Neidon", "Thatmo", "Nissee", "Plock", "Karen",
        };

        /// <summary>Stock <c>CelestialBody.Start</c>.</summary>
        internal static double Sphere(LoopWorldBody b, LoopWorldBody parent) => b.Sma * Math.Pow(b.Mu / parent.Mu, 0.4);

        /// <summary>Stock <c>Orbit.Init</c>.</summary>
        internal static double Period(LoopWorldBody b, LoopWorldBody parent) => 2.0 * Math.PI * Math.Sqrt(b.Sma * b.Sma * b.Sma / parent.Mu);

        internal static LoopWorld World(double zupAngleDeg = 0.0) => LoopWorld.From(StockAndOuterPlanets(), zupAngleDeg);
    }
}
