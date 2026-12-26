using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Forged flights at the bodies of Outer Planets Mod (<see cref="OuterPlanetsTable"/>), at least one per section of
    /// the rules file that can occur there. They are chosen for shapes the stock system does not have: a moon of a moon (Tal),
    /// a moon that goes round backwards (Thatmo), two moons on one orbit (Polta, Priax), a moon on a stretched and tilted orbit
    /// of two years (Nissee), spheres a few radii wide (Hale, Ovok, Tal), a pair of near equals (Plock, Karen), trips of tens
    /// of years.</summary>
    internal static class OuterPlanetsFlights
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
        private static Func<Stop> Again(string name) => () => Stop.Again(name);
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

        static OuterPlanetsFlights()
        {
            // 1 to 5 and 15: round one body.
            Add("tal-ground-orbit", "ground-to-orbit", Down("Tal"), Low("Tal", 15e3, 2));
            Add("hale-ground-orbit", "ground-to-orbit", Down("Hale"), Low("Hale", 12e3, 2));
            Add("slate-ground-station", "ground-to-station", Down("Slate"), At("A", "Slate", 80e3));
            Add("tekto-ground-station-tilted", "ground-to-station", Down("Tekto"), At("A", "Tekto", 150e3, 30));
            Add("tekto-two-stations", "station-to-station", At("A", "Tekto", 130e3), At("B", "Tekto", 400e3));
            Add("tal-two-stations", "station-to-station", At("A", "Tal", 15e3), At("B", "Tal", 45e3));
            Add("thatmo-three-stations", "next-station", At("A", "Thatmo", 60e3), At("B", "Thatmo", 200e3), At("C", "Thatmo", 500e3));
            Add("tekto-orbit-landing", "orbit-to-landing", Low("Tekto", 120e3, 2), Place("Tekto", 0.0, 40.0));
            Add("plock-tilted-orbit-landing", "orbit-to-landing", Low("Plock", 40e3, 2, 40), Place("Plock", 15.0, 60.0));
            Add("karen-ground-to-ground", "orbit-to-landing ground-to-orbit", Down("Karen"), Place("Karen", 5.0, 80.0));
            Add("slate-station-long-stay", "long-wait next-station", At("A", "Slate", 80e3), At("B", "Slate", 300e3, wait: 216000.0), At("C", "Slate", 600e3));

            // 6, 7 and 16: a planet and its moons.
            Add("wal-tal-orbit", "planet-to-own-moon planet-to-tilted-moon", Low("Wal", 60e3, 2), Low("Tal", 15e3, 2));
            Add("wal-station-tal-station", "planet-to-own-moon planet-to-tilted-moon", At("W", "Wal", 80e3), At("T", "Tal", 20e3));
            Add("tal-ground-wal-orbit", "planet-to-own-moon planet-to-tilted-moon", Down("Tal"), Low("Wal", 80e3, 2));
            Add("plock-karen-landing", "planet-to-own-moon", Low("Plock", 40e3, 2), Low("Karen", 20e3, 2), Down("Karen"));
            Add("neidon-thatmo-orbit", "planet-to-tilted-moon", Low("Neidon", 400e3, 2), Low("Thatmo", 60e3, 2));
            Add("neidon-nissee-orbit", "planet-to-tilted-moon", Low("Neidon", 400e3, 2), Low("Nissee", 15e3, 2));
            Add("sarnus-tekto-landing", "planet-to-own-moon planet-to-tilted-moon", Low("Sarnus", 700e3, 2), Low("Tekto", 120e3, 2), Down("Tekto"));
            Add("sarnus-ovok-orbit", "planet-to-own-moon planet-to-tilted-moon", Low("Sarnus", 700e3, 2), Low("Ovok", 15e3, 2));
            Add("hale-ovok-eeloo", "moon-to-moon", Low("Hale", 12e3), Low("Ovok", 15e3), Low("Eeloo", 40e3));
            Add("slate-station-tekto-station", "moon-to-moon", At("S", "Slate", 80e3), At("T", "Tekto", 130e3));
            Add("eeloo-ground-slate-landing", "moon-to-moon", Down("Eeloo"), Low("Slate", 40e3, 2), Down("Slate"));
            Add("polta-priax", "moon-to-moon", Low("Polta", 30e3, 2), Low("Priax", 20e3, 2));
            Add("tal-ground-polta-landing", "moon-to-moon", Down("Tal"), Low("Polta", 30e3, 2), Down("Polta"));
            Add("slate-ground-tekto-landing", "moon-to-moon", Down("Slate"), Low("Tekto", 120e3, 2), Down("Tekto"));
            Add("hale-tekto-orbits", "moon-to-moon", Low("Hale", 12e3, 2), Low("Tekto", 120e3, 2));
            Add("sarnus-slate-eeloo-ovok-orbits", "moon-to-moon", Low("Sarnus", 700e3), Low("Slate", 40e3), Low("Eeloo", 40e3), Low("Ovok", 15e3));
            Add("polta-ground-wal-orbit", "moon-to-moon", Down("Polta"), Low("Wal", 60e3, 2));
            Add("thatmo-nissee-orbits", "moon-to-moon", Low("Thatmo", 60e3, 2), Low("Nissee", 15e3, 2));

            // 8 to 11: from one planet's space to another's.
            Add("kerbin-sarnus-orbit", "planet-to-planet", Pad, Low("Kerbin", 100e3), Low("Sarnus", 1000e3, 2));
            Add("kerbin-plock-landing", "planet-to-planet", Pad, Low("Kerbin", 100e3), Low("Plock", 40e3, 2), Down("Plock"));
            Add("kerbin-plock-direct-landing", "planet-to-planet", Pad, Down("Plock"));
            Add("plock-ground-kerbin-orbit", "planet-to-planet", Down("Plock"), Low("Kerbin", 120e3, 2));
            Add("kerbin-ground-urlum-station", "planet-to-planet", Pad, At("U", "Urlum", 1000e3));
            Add("kerbin-ground-sarnus-station", "planet-to-planet", Pad, At("S", "Sarnus", 1500e3));
            Add("jool-station-sarnus-station", "station-to-planet", At("J", "Jool", 1500e3), At("S", "Sarnus", 1500e3));
            Add("kerbin-station-sarnus-station", "station-to-planet", At("K", "Kerbin", 200e3), At("S", "Sarnus", 1500e3));
            Add("tekto-ground-kerbin-orbit", "moon-to-planet", Down("Tekto"), Low("Kerbin", 120e3, 2));
            Add("tal-ground-kerbin-orbit", "moon-to-planet", Down("Tal"), Low("Kerbin", 120e3, 2));
            Add("tal-orbit-kerbin-orbit", "moon-to-planet", Low("Tal", 15e3, 2), Low("Kerbin", 120e3, 2));
            Add("kerbin-tekto-direct-landing", "planet-to-far-moon", Pad, Down("Tekto"));
            Add("kerbin-eeloo-orbit", "planet-to-far-moon", Pad, Low("Eeloo", 40e3, 2));
            Add("kerbin-ground-slate-station", "planet-to-far-moon", Pad, At("S", "Slate", 80e3));
            Add("kerbin-slate-tekto-landing", "planet-to-far-moon moon-to-moon", Pad, Low("Slate", 40e3, 2), Low("Tekto", 120e3, 2), Down("Tekto"));
            Add("kerbin-sarnus-orbit-hale", "planet-to-far-moon", Pad, Low("Sarnus", 1000e3, 2), Low("Hale", 12e3, 2));
            Add("kerbin-tal-landing", "planet-to-far-moon", Pad, Low("Tal", 15e3, 2), Down("Tal"));
            Add("kerbin-thatmo-orbit", "planet-to-far-moon planet-to-tilted-moon", Pad, Low("Thatmo", 60e3, 2));
            Add("kerbin-karen-orbit", "planet-to-far-moon", Pad, Low("Karen", 20e3, 2));

            // 12 to 14: passes, burns on the way, round trips.
            // Kerbin's moons are too light to turn a ship that leaves fast enough for Sarnus, so the pass is by a moon out there.
            Add("sarnus-past-tekto-urlum", "past-a-moon", Low("Sarnus", 700e3, 2), Past("Tekto", 150e3), Low("Urlum", 1000e3, 2));
            Add("urlum-past-wal-kerbin", "past-a-moon", Low("Urlum", 500e3, 2), Past("Wal", 50e3), Low("Kerbin", 120e3, 2));
            Add("kerbin-sarnus-burn-round-the-sun", "burn-round-the-sun", Pad, Low("Sun", 30e9, 0.1), Low("Sarnus", 1000e3, 2));
            Add("kerbin-past-jool-sarnus", "fits-no-rule", Pad, Past("Jool", 250e3), Low("Sarnus", 1000e3, 2));
            Add("kerbin-past-tekto-slate", "fits-no-rule", Pad, Past("Tekto", 100e3), Low("Slate", 80e3, 2));
            Add("kerbin-sarnus-moon-and-back", "fits-no-rule", Pad, Down("Slate"), Down("Kerbin"));
        }
    }
}
