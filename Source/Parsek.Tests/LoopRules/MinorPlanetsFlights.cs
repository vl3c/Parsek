using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Forged flights at the bodies of Minor Planets Expansion (<see cref="MinorPlanetsTable"/>), at least one per section
    /// of the rules file that can occur there. They are chosen for shapes that neither the stock system nor Outer Planets Mod
    /// has: rocks a kilometre wide (Edas, Lint Mikey, Geito), planets on very stretched orbits (Lint Mikey 0.64, Soden 0.84,
    /// Geito 0.97), one that goes round the Sun backwards (Geito), planets on steep orbits (Crokslev, Havous), moons with a
    /// sphere of 20 km (Kal, Flake), and years of up to twelve thousand of Kerbin's (Soden).</summary>
    internal static class MinorPlanetsFlights
    {
        private static readonly List<ForgedFlights.Entry> entries = new List<ForgedFlights.Entry>();

        private static void Add(string name, string sections, params Func<Stop>[] stops) => entries.Add(new ForgedFlights.Entry
        {
            Name = name, Sections = sections.Split(' '), Stops = () => stops.Select(s => s()).ToArray(),
        });

        private static Func<Stop> Pad => () => Stop.Ground("Kerbin", -0.0972, -74.5577);
        private static Func<Stop> Down(string body, double wait = 60.0) => () => Stop.Ground(body, waitSeconds: wait);
        private static Func<Stop> Place(string body, double lat, double lon) => () => Stop.Ground(body, lat, lon);
        private static Func<Stop> Low(string body, double altitude, double laps = 1.0, double inc = double.NaN) => () => Stop.Orbit(body, altitude, laps, inc);
        private static Func<Stop> At(string name, string body, double altitude, double inc = double.NaN, double wait = 600.0)
            => () => Stop.Station(name, body, altitude, inc, waitSeconds: wait);
        private static Func<Stop> Past(string body, double altitude) => () => Stop.FlyBy(body, altitude);

        internal static IReadOnlyList<ForgedFlights.Entry> All => entries;
        internal static IEnumerable<string> Names => entries.Select(e => e.Name);
        internal static ForgedFlights.Entry Get(string name) => entries.Find(e => e.Name == name) ?? throw new ArgumentException("no such flight " + name);

        internal static ForgedFlight Make(LoopWorld world, string name)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Get(name).Stops());
            f.Name = name;
            return f;
        }

        static MinorPlanetsFlights()
        {
            // 1 to 5 and 15: round one body.
            Add("edas-ground-orbit", "ground-to-orbit", Down("Edas"), Low("Edas", 9e3, 2));
            Add("lintmikey-ground-orbit", "ground-to-orbit", Down("LintMikey"), Low("LintMikey", 5e3, 2));
            Add("geito-ground-orbit", "ground-to-orbit", Down("Geito"), Low("Geito", 5e3, 2));
            Add("vant-ground-station", "ground-to-station", Down("Vant"), At("A", "Vant", 40e3));
            Add("ervo-ground-station-tilted", "ground-to-station", Down("Ervo"), At("A", "Ervo", 80e3, 30));
            Add("vant-two-stations", "station-to-station", At("A", "Vant", 40e3), At("B", "Vant", 150e3));
            Add("flake-two-stations", "station-to-station", At("A", "Flake", 3e3), At("B", "Flake", 9e3));
            Add("zore-three-stations", "next-station", At("A", "Zore", 40e3), At("B", "Zore", 100e3), At("C", "Zore", 250e3));
            Add("ervo-orbit-landing", "orbit-to-landing", Low("Ervo", 70e3, 2), Place("Ervo", 0.0, 40.0));
            Add("crokslev-tilted-orbit-landing", "orbit-to-landing", Low("Crokslev", 30e3, 2, 40), Place("Crokslev", 15.0, 60.0));
            Add("soden-ground-to-ground", "orbit-to-landing ground-to-orbit", Down("Soden"), Place("Soden", 5.0, 80.0));
            Add("havous-station-long-stay", "long-wait next-station", At("A", "Havous", 60e3), At("B", "Havous", 120e3, wait: 216000.0), At("C", "Havous", 200e3));

            // 6, 7 and 16: a planet and its moons.
            Add("havous-kal-orbit", "planet-to-own-moon planet-to-tilted-moon", Low("Havous", 60e3, 2), Low("Kal", 5e3, 2));
            Add("havous-kiki-landing", "planet-to-tilted-moon planet-to-own-moon", Low("Havous", 60e3, 2), Low("KiKi", 8e3, 2), Down("KiKi"));
            Add("mracksis-station-flake-station", "planet-to-tilted-moon planet-to-own-moon", At("M", "Mracksis", 50e3), At("F", "Flake", 5e3));
            Add("ervo-archae-landing", "planet-to-own-moon planet-to-tilted-moon", Low("Ervo", 70e3, 2), Low("Archae", 20e3, 2), Down("Archae"));
            Add("archae-ground-ervo-orbit", "planet-to-own-moon planet-to-tilted-moon", Down("Archae"), Low("Ervo", 80e3, 2));
            Add("soden-lon-orbit", "planet-to-tilted-moon planet-to-own-moon", Low("Soden", 40e3, 2), Low("Lon", 8e3, 2));
            Add("kal-ground-kiki-orbit", "moon-to-moon", Down("Kal"), Low("KiKi", 8e3, 2));
            Add("kiki-ground-kal-landing", "moon-to-moon", Down("KiKi"), Low("Kal", 5e3, 2), Down("Kal"));

            // 8 to 11: from one planet's space to another's.
            Add("kerbin-vant-landing", "planet-to-planet", Pad, Low("Kerbin", 100e3), Low("Vant", 40e3, 2), Down("Vant"));
            Add("vant-ground-kerbin-orbit", "planet-to-planet", Down("Vant"), Low("Kerbin", 120e3, 2));
            Add("kerbin-ground-vant-station", "planet-to-planet", Pad, At("V", "Vant", 60e3));
            Add("kerbin-station-zore-station", "station-to-planet", At("K", "Kerbin", 200e3), At("Z", "Zore", 60e3));
            Add("vant-station-zore-station", "station-to-planet", At("V", "Vant", 60e3), At("Z", "Zore", 60e3));
            Add("kerbin-edas-landing", "planet-to-planet", Pad, Low("Kerbin", 100e3), Low("Edas", 10e3, 2), Down("Edas"));
            Add("edas-ground-kerbin-orbit", "planet-to-planet", Down("Edas"), Low("Kerbin", 120e3, 2));
            Add("kerbin-lintmikey-orbit", "planet-to-planet", Pad, Low("Kerbin", 100e3), Low("LintMikey", 8e3, 2));
            Add("lintmikey-ground-kerbin-orbit", "planet-to-planet", Down("LintMikey"), Low("Kerbin", 120e3, 2));
            Add("kerbin-geito-orbit", "planet-to-planet", Pad, Low("Kerbin", 100e3), Low("Geito", 20e3, 2));
            Add("geito-ground-kerbin-orbit", "planet-to-planet", Down("Geito"), Low("Kerbin", 120e3, 2));
            Add("kerbin-crokslev-direct-landing", "planet-to-planet", Pad, Down("Crokslev"));
            Add("kerbin-havous-orbit", "planet-to-planet", Pad, Low("Kerbin", 100e3), Low("Havous", 80e3, 2));
            Add("kerbin-mracksis-landing", "planet-to-planet", Pad, Low("Kerbin", 100e3), Low("Mracksis", 50e3, 2), Down("Mracksis"));
            Add("kerbin-ervo-direct-landing", "planet-to-planet", Pad, Down("Ervo"));
            Add("ervo-ground-kerbin-orbit", "planet-to-planet", Down("Ervo"), Low("Kerbin", 120e3, 2));
            Add("kerbin-soden-orbit", "planet-to-planet", Pad, Low("Kerbin", 100e3), Low("Soden", 60e3, 2));
            Add("archae-ground-kerbin-orbit", "moon-to-planet", Down("Archae"), Low("Kerbin", 120e3, 2));
            Add("flake-orbit-kerbin-orbit", "moon-to-planet", Low("Flake", 5e3, 2), Low("Kerbin", 120e3, 2));
            Add("kerbin-archae-landing", "planet-to-far-moon", Pad, Low("Archae", 20e3, 2), Down("Archae"));
            Add("kerbin-kal-orbit", "planet-to-far-moon", Pad, Low("Kal", 8e3, 2));
            Add("kerbin-ground-kiki-station", "planet-to-far-moon", Pad, At("K", "KiKi", 10e3));

            // 12 to 14: passes, burns on the way, round trips.
            Add("kerbin-vant-burn-round-the-sun", "burn-round-the-sun", Pad, Low("Sun", 20e9, 0.1), Low("Vant", 40e3, 2));
            Add("kerbin-past-duna-vant", "fits-no-rule burn-round-the-sun", Pad, Past("Duna", 100e3), Low("Vant", 40e3, 2));
            Add("kerbin-vant-and-back", "fits-no-rule", Pad, Down("Vant"), Down("Kerbin"));
            Add("sarnus-past-tekto-havous", "past-a-moon", Low("Sarnus", 700e3, 2), Past("Tekto", 150e3), Low("Havous", 80e3, 2));
        }
    }
}
