using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The system of <see cref="OuterPlanetsTable"/> with Minor Planets Expansion in it too, as a table for
    /// <see cref="LoopWorld.From"/>. The mod is an expansion of Outer Planets Mod and moves its far bodies out when it finds it.
    ///
    /// <para>Every number a body's config writes is the config's own: release 1.1.1, the version
    /// <c>harness/provision/pins.toml</c> pins, <c>MPE/KopConfigs/*.cfg</c> with <c>Patches/PlanetMods/MPE_OPM.cfg</c> (the orbits of
    /// Crokslev, Ervo, Havous, Mracksis and Soden) applied. <c>Patches/Settings/MPE_GeitoNerf.cfg</c> (Geito tilted by 162.26) is not:
    /// the release ships <c>MPE-Settings.cfg</c> with <c>GeitoNerf = False</c>, whatever the comment beside it calls the default.
    /// What no config writes is worked out as <see cref="OuterPlanetsTable"/> says.</para>
    ///
    /// <para>Three traps in the configs. The patch for Outer Planets edits Crokslev's <c>meanAnomalyAtEpoch</c>, but the body writes
    /// <c>meanAnomalyAtEpochD</c>, in degrees: Module Manager edits only a key that is there, so the angle stays the body's own.
    /// KiKi writes <c>SphereOfInfluence</c> with a capital, which Kopernicus' parser, that tells capitals apart, does not read: its
    /// sphere is the worked out one. The other mean anomalies are degrees by their size and read as radians, many turns of them.</para>
    /// </summary>
    internal static class MinorPlanetsTable
    {
        internal static LoopWorldBody[] StockOuterAndMinorPlanets()
        {
            var table = OuterPlanetsTable.StockAndOuterPlanets().ToDictionary(b => b.Name, StringComparer.Ordinal);

            void Add(string name, string parent, double sma, double ecc, double inc, double lan, double argPe, double anomaly, double epoch,
                double radius, double gee, double startAngle, double turnSeconds = 0.0, double air = 0.0, double sphere = 0.0)
            {
                var b = new LoopWorldBody
                {
                    Name = name, Parent = parent, Sma = sma, Ecc = ecc, IncDeg = inc, LanDeg = lan, ArgPeDeg = argPe,
                    MeanAnomalyAtEpoch = anomaly, Epoch = epoch, Radius = radius, Mu = gee * OuterPlanetsTable.OneG * radius * radius,
                    InitialRotationDeg = startAngle, AtmosphereDepth = air, Soi = sphere, RotationPeriod = turnSeconds, TidallyLocked = turnSeconds == 0.0,
                };
                if (b.Soi == 0.0) b.Soi = OuterPlanetsTable.Sphere(b, table[parent]);
                if (b.TidallyLocked) b.RotationPeriod = OuterPlanetsTable.Period(b, table[parent]);
                table.Add(name, b);
            }

            // The start angle is the template's: Mun and Minmus 230, Laythe 90, Gilly 5, Eeloo 25, Vall 0.
            Add("Edas", "Sun", 21809870000, 0.2226, 10.828, 304.32, 7, 178.82, 1, 2000, 0.0259, 230, 14000);
            Add("Vant", "Sun", 35331876000, 0.08874, 7.14043, 103.85136, 151.19853, 20.86384, 1, 69000, 0.049, 230, 20000);
            Add("Zore", "Sun", 43692100000, 0.140, 3.095, 150.352, 228.047, 323.379, 1, 34500, 0.049, 5, 15000);
            Add("LintMikey", "Sun", 51806000000, 0.64102, 7.0405, 122.11, 12.780, 303.71, 1, 550, 0.00015, 5, 18000);
            Add("Geito", "Sun", 153396400000, 0.96714, 102.26, 58.42, 161.33, 218.38, 1, 1000, 0.0003, 5, 54000);
            Add("Crokslev", "Sun", 236693800000, 0.03, 23.382, 300.43, 242.9, 305.729578037 * Math.PI / 180.0, 1, 32500, 0.025, 230, 15000);
            Add("Havous", "Sun", 647500000000, 0.19, 13.21, 122.11, 237.56, 226.6, 6, 116666, 0.143, 0, 5588.64751);
            Add("Kal", "Havous", 406750, 0.001, 0.02, 245, 34, 12, 6, 3000, 0.00085, 230, sphere: 20000);
            Add("KiKi", "Havous", 3526750, 0.11, 11.45, 256, 123, 85, 6, 5320, 0.0016, 5, 19440);
            Add("Mracksis", "Sun", 679620000000, 0.16126, 7.5, 122.11, 294.834, 165.514, 6, 71500, 0.121, 25, 18000);
            Add("Flake", "Mracksis", 659162, 0.05, 5, 12, 213, 45, 6, 2000, 0.0003, 230, sphere: 20000);
            Add("Ervo", "Sun", 1013380000000, 0.4, 10.5, 35.9, 151.7, 205, 6, 192000, 0.162, 90, 28800, 44000);
            Add("Archae", "Ervo", 1486000, 0.03, 1.2, 130, 30, 25, 6, 55000, 0.06, 0);
            Add("Soden", "Sun", 7200000000000, 0.84123, 11.929, 144.32, 311.53, 358.04, 6, 61000, 0.1, 230, 45000);
            Add("Lon", "Soden", 1462950, 0.2, 9.8, 124, 7, 123, 6, 5000, 0.002, 5, 14000);
            return InGameOrder(table.Values.ToArray());
        }

        /// <summary>The bodies in the order the game numbers them (<c>flightGlobalsIndex</c>), which a save's ORBIT REF names. No
        /// config writes the numbers. Kopernicus works them out (<c>Loader.PostApply</c>, <c>AssignFlightGlobalsIndices</c>): stock's
        /// keep 0 to 16, and the others follow from 17 on, planet by planet and each planet's moons after it, nearest highest point
        /// first. Lane OPM-10 pins the number of a body where a forged save stands a station.</summary>
        internal static LoopWorldBody[] InGameOrder(LoopWorldBody[] bodies)
        {
            var order = Enumerable.Range(0, StockBodies).Select(i => bodies.Single(b => b.Name == SplitRuleV4.BodyNameOfIndex(i))).ToList();
            void Below(string parent)
            {
                foreach (LoopWorldBody b in bodies.Where(b => b.Parent == parent).OrderBy(b => b.Sma * (1.0 + b.Ecc)))
                {
                    if (!order.Contains(b)) order.Add(b);
                    Below(b.Name);
                }
            }
            Below("Sun");
            return order.ToArray();
        }

        private const int StockBodies = 17;

        /// <summary>The number the game gives a body with both mods in.</summary>
        internal static int GameNumber(string body)
        {
            int n = Array.FindIndex(StockOuterAndMinorPlanets(), b => b.Name == body);
            return n >= 0 ? n : throw new ArgumentException("the game has no number for " + body);
        }

        /// <summary>The bodies the mod adds.</summary>
        internal static readonly string[] Names =
        {
            "Edas", "Vant", "Zore", "LintMikey", "Geito", "Crokslev", "Havous", "Kal", "KiKi", "Mracksis", "Flake", "Ervo", "Archae", "Soden", "Lon",
        };

        /// <summary>The spheres a config writes and the game reads.</summary>
        internal static readonly string[] OwnSphere = { "Hale", "Ovok", "Kal", "Flake" };

        internal static LoopWorld World(double zupAngleDeg = 0.0) => LoopWorld.From(StockOuterAndMinorPlanets(), zupAngleDeg);
    }
}
