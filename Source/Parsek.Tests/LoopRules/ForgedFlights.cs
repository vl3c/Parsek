using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Named forged flights, at least one per section of docs/dev/route-and-loop-rules.md and per case of its coverage check.
    /// Every one is flown in the stock system; the dates are the first that the forge finds from <see cref="FromUT"/> on.
    /// </summary>
    internal static partial class ForgedFlights
    {
        internal const double FromUT = 1.0e5;

        internal sealed class Entry
        {
            internal string Name;
            /// <summary>The section ids of the rules file this flight is an example of.</summary>
            internal string[] Sections;
            internal Func<Stop[]> Stops;
            /// <summary>The stop a lander goes to while its mother ship waits in the orbit before it; 0 with one ship.</summary>
            internal int LanderStop;
            /// <summary>How far through that orbit the lander is let go.</summary>
            internal double ReleaseShare;
            /// <summary>A burn wanted a little earlier or later is often the same burn: the orbit points the right way once a lap.
            /// The two cost the same but for the last digits, and which is taken decides where the search goes on, 151 s apart at
            /// the end of the flight of FFL-26. Set, such a step is always taken. Not for all: it gives another flight than
            /// the lanes and tables have where the digits said no (FFL-25, FFL-57; todo FORGED-FLIGHT-TIMES-BY-ROUNDING).</summary>
            internal bool TakesLevel;
            /// <summary>The player leaves the ship in its long wait and flies it on later (<see cref="ForgeWriter.SavesInWaitsOver"/>).</summary>
            internal bool IsLeftInItsWait;
        }

        private static readonly List<Entry> entries = new List<Entry>();

        private static void Add(string name, string sections, Func<Stop[]> stops)
            => entries.Add(new Entry { Name = name, Sections = sections.Split(' '), Stops = stops });

        // The stay on the ground is the one after which the two ships meet (MotherShip.StayToMeet).
        private static void AddWithLander(string name, string sections, int landerStop, double releaseShare, Func<Stop[]> stops)
        {
            Add(name, sections, stops);
            entries[entries.Count - 1].LanderStop = landerStop;
            entries[entries.Count - 1].ReleaseShare = releaseShare;
        }

        private static Stop[] S(params Stop[] stops) => stops;
        private static Stop Pad() => Stop.Ground("Kerbin", -0.0972, -74.5577);
        private static Stop Down(string body, double wait = 60.0) => Stop.Ground(body, waitSeconds: wait);
        private static Stop Low(string body, double altitude, double laps = 1.0) => Stop.Orbit(body, altitude, laps);

        internal static IReadOnlyList<Entry> All => entries;
        internal static IEnumerable<string> Names => entries.Select(e => e.Name);
        /// <summary>Also by the name of <see cref="ForgedSave.OldRoute"/>'s presets: the same flight.</summary>
        internal static Entry Get(string name)
        {
            string flight = name.StartsWith(ForgedSave.OldRoute, StringComparison.Ordinal) ? name.Substring(ForgedSave.OldRoute.Length) : name;
            return entries.Find(e => e.Name == flight) ?? throw new ArgumentException("no forged flight " + name);
        }

        /// <summary>The flight as the player loops it, or as the supply route the product offers of it, with its stations live;
        /// switched on <paramref name="laterYears"/> after its end.</summary>
        internal static LoopFlight Play(LoopWorld world, string name, bool route, double laterYears = 0.0)
            => Play(world, Make(world, name), route, laterYears);

        internal static LoopFlight Play(LoopWorld world, ForgedFlight f, bool route, double laterYears = 0.0)
        {
            f.AddStationsTo(world);
            f.PutInStore();
            HashSet<string> leftOut = f.AsLoopMission().ExcludedIntervalKeys;
            LoopFlight l = LoopFlight.FromStore(world, f.Name);
            l.NowUT += laterYears * Situations.YearSeconds;
            return route ? l.AsRoute() : l.Loop(m => m.ExcludedIntervalKeys.UnionWith(leftOut));
        }

        /// <summary>Forges it in the world given and names it; its stations are not added to the world.</summary>
        internal static ForgedFlight Make(LoopWorld world, string name)
        {
            Entry entry = Get(name);
            ForgeWriter.SavesInWaitsOver = entry.IsLeftInItsWait ? LeftInWaitsOverSeconds : 0.0;
            ForgedFlight f;
            try { f = FlightForge.Forge(world, FromUT, entry.TakesLevel, entry.Stops()); }
            finally { ForgeWriter.SavesInWaitsOver = 0.0; }
            f.Name = name;
            if (entry.LanderStop > 0) MotherShip.Part(f, entry.Stops(), entry.LanderStop, entry.ReleaseShare);
            return f;
        }

        static ForgedFlights()
        {
            // 1 to 5: round one body.
            Add("kerbin-orbit", "ground-to-orbit", () => S(Pad(), Low("Kerbin", 100e3, 3)));
            Add("kerbin-orbit-polar", "ground-to-orbit", () => S(Pad(), Stop.Orbit("Kerbin", 100e3, 3, 90)));
            Add("mun-ground-orbit", "ground-to-orbit", () => S(Down("Mun"), Low("Mun", 30e3, 2)));
            Add("kerbin-ground-station", "ground-to-station", () => S(Pad(), Stop.Station("A", "Kerbin", 150e3)));
            Add("kerbin-ground-orbit-station", "ground-to-station", () => S(Pad(), Low("Kerbin", 90e3, 2), Stop.Station("A", "Kerbin", 150e3)));
            Add("kerbin-ground-station-tilted", "ground-to-station", () => S(Pad(), Stop.Station("A", "Kerbin", 150e3, 30)));
            Add("kerbin-ground-station-polar", "ground-to-station", () => S(Pad(), Stop.Station("A", "Kerbin", 150e3, 90)));
            Add("kerbin-ground-station-stretched", "ground-to-station", () => S(Pad(), Stop.Station("A", "Kerbin", 150e3, double.NaN, 0.4)));
            // An orbit that turns with the planet, 2,863.33 km up: the station never passes over the pad again.
            Add("kerbin-ground-synchronous-station", "ground-to-station", () => S(Pad(), Stop.Station("A", "Kerbin", 2863.33e3)));
            Add("kerbin-ground-station-100-500", "ground-to-station", () => S(Pad(), Stop.Station("A", "Kerbin", 100e3, double.NaN, 200.0 / 900.0)));
            Add("kerbin-ground-orbit-station-landing", "ground-to-station orbit-to-landing", () => S(Pad(), Low("Kerbin", 90e3, 2),
                Stop.Station("A", "Kerbin", 150e3), Stop.Ground("Kerbin", -0.0972, -74.5577)));
            Add("mun-ground-station", "ground-to-station", () => S(Down("Mun"), Stop.Station("A", "Mun", 50e3)));
            Add("kerbin-two-stations", "station-to-station", () => S(Stop.Station("A", "Kerbin", 150e3), Stop.Station("B", "Kerbin", 400e3)));
            Add("kerbin-two-stations-down", "station-to-station", () => S(Stop.Station("A", "Kerbin", 400e3), Stop.Station("B", "Kerbin", 120e3)));
            Add("kerbin-two-stations-tilted", "station-to-station", () => S(Stop.Station("A", "Kerbin", 150e3, 20), Stop.Station("B", "Kerbin", 300e3, 20)));
            Add("mun-two-stations", "station-to-station", () => S(Stop.Station("A", "Mun", 40e3), Stop.Station("B", "Mun", 200e3)));
            Add("mun-low-two-stations", "station-to-station", () => S(Stop.Station("A", "Mun", 20e3), Stop.Station("B", "Mun", 200e3)));
            Add("kerbin-three-stations", "next-station", () => S(Stop.Station("A", "Kerbin", 150e3), Stop.Station("B", "Kerbin", 400e3), Stop.Station("C", "Kerbin", 900e3)));
            Add("kerbin-station-and-back", "next-station", () => S(Stop.Station("A", "Kerbin", 150e3), Stop.Station("B", "Kerbin", 400e3), Stop.Again("A")));
            Add("kerbin-ground-two-stations", "next-station ground-to-station", () => S(Pad(), Stop.Station("A", "Kerbin", 150e3), Stop.Station("B", "Kerbin", 400e3)));
            Add("kerbin-station-ground-station", "next-station ground-to-station long-wait", () => S(Pad(), Stop.Station("A", "Kerbin", 150e3, 5), Stop.Ground("Kerbin", 0.0, 20.0), Stop.Again("A")));
            Add("kerbin-orbit-landing", "orbit-to-landing", () => S(Low("Kerbin", 100e3, 2), Stop.Ground("Kerbin", -0.0972, -74.5577)));
            Add("kerbin-tilted-orbit-landing", "orbit-to-landing", () => S(Stop.Orbit("Kerbin", 100e3, 2, 45), Stop.Ground("Kerbin", 20.0, 50.0)));
            Add("mun-orbit-landing", "orbit-to-landing", () => S(Low("Mun", 30e3, 2), Stop.Ground("Mun", 0.0, 40.0)));
            Add("mun-station-landing", "orbit-to-landing", () => S(Stop.Station("A", "Mun", 50e3), Stop.Ground("Mun", 0.0, 40.0)));
            Add("mun-ground-to-ground", "orbit-to-landing ground-to-orbit", () => S(Down("Mun"), Stop.Ground("Mun", 10.0, 50.0)));

            // 6, 7 and 16: a planet and its moons.
            Add("kerbin-mun-orbit", "planet-to-own-moon", () => S(Pad(), Low("Kerbin", 90e3), Low("Mun", 30e3, 2)));
            Add("kerbin-mun-landing", "planet-to-own-moon", () => S(Pad(), Low("Kerbin", 90e3), Low("Mun", 30e3, 2), Down("Mun")));
            Add("kerbin-mun-direct-landing", "planet-to-own-moon", () => S(Pad(), Down("Mun")));
            Add("kerbin-ground-mun-station", "planet-to-own-moon", () => S(Pad(), Stop.Station("M", "Mun", 50e3)));
            // The low orbit they leave from is not round, or not level: nothing can be waited out in it.
            Add("kerbin-oval-orbit-mun-station", "planet-to-own-moon", () => S(Pad(), Stop.Orbit("Kerbin", 90e3, 1, double.NaN, 0.1), Stop.Station("M", "Mun", 50e3)));
            Add("kerbin-tilted-orbit-mun-station", "planet-to-own-moon", () => S(Pad(), Stop.Orbit("Kerbin", 90e3, 1, 5), Stop.Station("M", "Mun", 50e3)));
            Add("kerbin-mun-station-landing", "planet-to-own-moon", () => S(Pad(), Stop.Station("M", "Mun", 50e3), Down("Kerbin")));
            Add("mun-station-kerbin-landing", "planet-to-own-moon", () => S(Stop.Station("M", "Mun", 50e3), Down("Kerbin")));
            Add("kerbin-station-mun-station", "planet-to-own-moon", () => S(Stop.Station("K", "Kerbin", 200e3), Stop.Station("M", "Mun", 50e3)));
            Add("kerbin-station-low-mun-station", "planet-to-own-moon", () => S(Stop.Station("K", "Kerbin", 200e3), Stop.Station("M", "Mun", 20e3)));
            // From a station down to the Mun and on to another station.
            Add("kerbin-station-mun-ground-mun-station", "planet-to-own-moon", () => S(Stop.Station("K", "Kerbin", 150e3), Down("Mun"), Stop.Station("M", "Mun", 50e3)));
            Add("kerbin-station-mun-ground-kerbin-station", "planet-to-own-moon", () => S(Stop.Station("K", "Kerbin", 150e3), Down("Mun"), Stop.Station("B", "Kerbin", 400e3)));
            Add("mun-station-mun-ground-kerbin-station", "planet-to-own-moon", () => S(Stop.Station("M", "Mun", 50e3), Down("Mun"), Stop.Station("B", "Kerbin", 400e3)));
            // From a station to the moon and back to it.
            Add("kerbin-station-mun-ground-and-back", "planet-to-own-moon", () => S(Stop.Station("K", "Kerbin", 150e3), Down("Mun"), Stop.Again("K")));
            Add("kerbin-station-mun-orbit-and-back", "planet-to-own-moon", () => S(Stop.Station("K", "Kerbin", 150e3), Low("Mun", 30e3, 2), Stop.Again("K")));
            Add("kerbin-station-minmus-ground-and-back", "planet-to-tilted-moon planet-to-own-moon", () => S(Stop.Station("K", "Kerbin", 150e3), Down("Minmus"), Stop.Again("K")));
            Add("mun-ground-kerbin-orbit", "planet-to-own-moon", () => S(Down("Mun"), Low("Kerbin", 120e3, 2)));
            Add("mun-station-kerbin-station", "planet-to-own-moon", () => S(Stop.Station("M", "Mun", 50e3), Stop.Station("K", "Kerbin", 200e3)));
            Add("kerbin-mun-and-back", "planet-to-own-moon fits-no-rule", () => S(Pad(), Down("Mun", 21600.0), Down("Kerbin")));
            Add("duna-ike", "planet-to-own-moon", () => S(Low("Duna", 80e3, 2), Low("Ike", 30e3, 2)));
            Add("kerbin-minmus-orbit", "planet-to-tilted-moon planet-to-own-moon", () => S(Pad(), Low("Kerbin", 90e3), Low("Minmus", 20e3, 2)));
            Add("kerbin-minmus-landing", "planet-to-tilted-moon planet-to-own-moon", () => S(Pad(), Low("Minmus", 20e3, 2), Down("Minmus")));
            Add("kerbin-ground-minmus-station", "planet-to-tilted-moon", () => S(Pad(), Stop.Station("N", "Minmus", 30e3)));
            Add("kerbin-oval-orbit-minmus-station", "planet-to-tilted-moon", () => S(Pad(), Stop.Orbit("Kerbin", 90e3, 1, double.NaN, 0.1), Stop.Station("N", "Minmus", 30e3)));
            Add("minmus-ground-kerbin-orbit", "planet-to-tilted-moon", () => S(Down("Minmus"), Low("Kerbin", 120e3, 2)));
            Add("minmus-refinery-run-and-back", "planet-to-tilted-moon", () => S(Stop.Base("Minmus", 0.0, 20.0), Stop.Station("K", "Kerbin", 200e3), Down("Minmus")));
            Add("eve-gilly", "planet-to-tilted-moon", () => S(Low("Eve", 150e3, 2), Low("Gilly", 10e3, 2)));
            Add("mun-ground-minmus-orbit", "moon-to-moon planet-to-tilted-moon", () => S(Down("Mun"), Low("Minmus", 20e3, 2)));
            Add("minmus-station-mun-station", "moon-to-moon planet-to-tilted-moon", () => S(Stop.Station("N", "Minmus", 30e3), Stop.Station("M", "Mun", 50e3)));
            Add("laythe-vall-tylo", "moon-to-moon", () => S(Low("Laythe", 80e3), Low("Vall", 50e3), Low("Tylo", 50e3)));
            Add("tylo-pol", "moon-to-moon planet-to-tilted-moon", () => S(Low("Tylo", 50e3, 2), Low("Pol", 20e3, 2)));
            Add("mun-minmus-stations-and-home", "next-station moon-to-moon", () => S(Pad(), Stop.Station("M", "Mun", 50e3), Stop.Station("N", "Minmus", 30e3), Down("Kerbin")));

            // 8 to 11: from one planet's space to another's.
            Add("kerbin-duna-orbit", "planet-to-planet", () => S(Pad(), Low("Kerbin", 100e3, 2), Low("Duna", 80e3, 3)));
            // A probe of the ship's own stays behind in the orbit they leave from (todo LOOP-PROBE-LEFT-AT-KERBIN-STOPS-THE-TURNS).
            Add("kerbin-probe-duna-orbit", "planet-to-planet", () => S(Pad(), Low("Kerbin", 100e3, 3).LeavesAProbe(), Low("Duna", 80e3, 3)));
            // One stays at each end: round the planet they leave and round the one they reach (OrbitCompanyTests).
            Add("kerbin-probe-duna-probe", "planet-to-planet", () => S(Pad(), Low("Kerbin", 100e3, 3).LeavesAProbe(), Low("Duna", 80e3, 3).LeavesAProbe()));
            Add("kerbin-probe-duna-station", "planet-to-planet", () => S(Pad(), Low("Kerbin", 100e3, 3).LeavesAProbe(), Stop.Station("D", "Duna", 100e3)));
            Add("kerbin-duna-landing", "planet-to-planet orbit-to-landing", () => S(Pad(), Low("Kerbin", 100e3, 2), Low("Duna", 80e3, 3), Down("Duna")));
            Add("kerbin-duna-tilted-orbit-landing", "planet-to-planet orbit-to-landing", () => S(Pad(), Low("Kerbin", 100e3, 2), Stop.Orbit("Duna", 80e3, 3, 40), Down("Duna")));
            // The ground turns about the pole and the station about its own orbit: it stays docked until both are in place.
            Add("kerbin-duna-tilted-station-landing", "planet-to-planet orbit-to-landing", () => S(Pad(), Stop.Station("D", "Duna", 200e3, 15), Down("Duna")));
            Add("kerbin-duna-tilted-station-base", "planet-to-planet orbit-to-landing", () => S(Pad(), Stop.Station("D", "Duna", 200e3, 15), Stop.AtBase("Duna Base", "Duna")));
            Add("kerbin-duna-direct-landing", "planet-to-planet", () => S(Pad(), Stop.Ground("Duna", 0.0, 30.0)));
            Add("kerbin-ground-duna-station", "planet-to-planet", () => S(Pad(), Stop.Station("D", "Duna", 100e3)));
            // Longer than three of its windows, so four ships are under way at once: the route of FFL-50 and FFL-51.
            Add("kerbin-ground-jool-station", "planet-to-planet", () => S(Pad(), Stop.Station("J", "Jool", 3000e3)));
            Add("kerbin-eve-orbit", "planet-to-planet", () => S(Pad(), Low("Kerbin", 100e3), Low("Eve", 150e3, 2)));
            Add("kerbin-eve-direct-landing", "planet-to-planet", () => S(Pad(), Down("Eve")));
            Add("kerbin-moho-direct-landing", "planet-to-planet", () => S(Pad(), Down("Moho")));
            Add("kerbin-dres-orbit", "planet-to-planet", () => S(Pad(), Low("Dres", 50e3, 2)));
            Add("kerbin-jool-orbit", "planet-to-planet", () => S(Pad(), Low("Jool", 1000e3, 2)));
            Add("kerbin-eeloo-orbit", "planet-to-planet", () => S(Pad(), Low("Eeloo", 50e3, 2)));
            Add("duna-ground-kerbin-landing", "planet-to-planet", () => S(Down("Duna"), Down("Kerbin")));
            Add("moho-ground-kerbin-orbit", "planet-to-planet", () => S(Down("Moho"), Low("Kerbin", 120e3, 2)));
            // Longer than any other flight is against its window, almost all of it on the way: the most ships at once (FFL-30).
            Add("moho-eeloo-landing", "planet-to-planet", () => S(Down("Moho"), Down("Eeloo", 9e6)));
            Add("eeloo-ground-kerbin-orbit", "planet-to-planet", () => S(Down("Eeloo"), Low("Kerbin", 120e3, 2)));
            Add("kerbin-duna-airbrake-station", "planet-to-planet", () => S(Pad(), Stop.AirBrake("Duna", 15e3, 2000e3), Stop.Station("D", "Duna", 100e3)));
            Add("kerbin-duna-station-ike-landing", "planet-to-far-moon planet-to-planet", () => S(Pad(), Stop.Station("D", "Duna", 60e3, 0.0), Down("Ike")));
            Add("kerbin-duna-station-ike-station", "planet-to-far-moon", () => S(Pad(), Stop.Station("D", "Duna", 60e3, 0.0), Stop.Station("I", "Ike", 20e3, 0.0)));
            Add("kerbin-two-duna-stations", "planet-to-planet", () => S(Pad(), Stop.Station("D", "Duna", 60e3, 0.0), Stop.Station("E", "Duna", 300e3, 0.0)));
            Add("kerbin-duna-airbrake-station-landing", "planet-to-planet", () => S(Pad(), Stop.AirBrake("Duna", 15e3, 2000e3), Stop.Station("D", "Duna", 100e3, 0.0), Down("Duna")));
            Add("kerbin-station-duna-station", "station-to-planet", () => S(Stop.Station("K", "Kerbin", 200e3), Stop.Station("D", "Duna", 100e3)));
            Add("kerbin-station-jool-station", "station-to-planet", () => S(Stop.Station("K", "Kerbin", 200e3), Stop.Station("J", "Jool", 3000e3)));
            Add("kerbin-station-duna-direct-landing", "station-to-planet", () => S(Stop.Station("K", "Kerbin", 200e3), Down("Duna")));
            Add("kerbin-ground-station-duna-station", "station-to-planet next-station", () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Stop.Station("D", "Duna", 100e3)));
            // The stops are more than three windows apart, so every ship but the last has docked at one and not at the other: FFL-52.
            Add("kerbin-ground-station-jool-station", "station-to-planet next-station", () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Stop.Station("J", "Jool", 3000e3)));
            Add("mun-ground-duna-orbit", "moon-to-planet", () => S(Down("Mun"), Low("Duna", 80e3, 2)));
            Add("minmus-ground-duna-orbit", "moon-to-planet planet-to-tilted-moon", () => S(Down("Minmus"), Low("Duna", 80e3, 2)));
            Add("mun-station-duna-station", "moon-to-planet station-to-planet", () => S(Stop.Station("M", "Mun", 50e3), Stop.Station("D", "Duna", 100e3)));
            Add("mun-ground-duna-landing", "moon-to-planet orbit-to-landing", () => S(Down("Mun"), Low("Duna", 80e3, 3), Down("Duna")));
            Add("minmus-orbit-duna-landing", "moon-to-planet orbit-to-landing planet-to-tilted-moon", () => S(Low("Minmus", 20e3, 2), Low("Duna", 80e3, 3), Down("Duna")));
            Add("mun-ground-duna-station", "moon-to-planet", () => S(Down("Mun"), Stop.Station("D", "Duna", 100e3)));
            Add("mun-orbit-duna-station-landing", "moon-to-planet orbit-to-landing", () => S(Low("Mun", 30e3, 2), Stop.Station("D", "Duna", 100e3), Down("Duna")));
            Add("mun-ground-ike-orbit", "moon-to-planet planet-to-far-moon", () => S(Down("Mun"), Low("Ike", 30e3, 2)));
            Add("mun-orbit-laythe-vall", "moon-to-planet planet-to-far-moon moon-to-moon", () => S(Low("Mun", 30e3, 2), Low("Laythe", 80e3), Low("Vall", 50e3)));
            Add("ike-ground-kerbin-orbit", "moon-to-planet", () => S(Down("Ike"), Low("Kerbin", 120e3, 2)));
            Add("ike-orbit-kerbin-landing", "moon-to-planet", () => S(Low("Ike", 30e3, 2), Low("Kerbin", 120e3, 2), Down("Kerbin")));
            Add("gilly-ground-kerbin-orbit", "moon-to-planet planet-to-tilted-moon", () => S(Down("Gilly"), Low("Kerbin", 120e3, 2)));
            Add("gilly-orbit-duna-orbit", "moon-to-planet planet-to-tilted-moon", () => S(Low("Gilly", 10e3, 2), Low("Duna", 80e3, 2)));
            Add("bop-ground-kerbin-orbit", "moon-to-planet planet-to-tilted-moon", () => S(Down("Bop"), Low("Kerbin", 120e3, 2)));
            Add("pol-orbit-kerbin-orbit", "moon-to-planet planet-to-tilted-moon", () => S(Low("Pol", 20e3, 2), Low("Kerbin", 120e3, 2)));
            Add("ike-ground-gilly-orbit", "moon-to-planet planet-to-far-moon planet-to-tilted-moon", () => S(Down("Ike"), Low("Gilly", 10e3, 2)));
            Add("bop-orbit-ike-landing", "moon-to-planet planet-to-far-moon planet-to-tilted-moon", () => S(Low("Bop", 40e3, 2), Down("Ike")));
            Add("kerbin-ike-orbit", "planet-to-far-moon", () => S(Pad(), Low("Ike", 30e3, 2)));
            Add("kerbin-ground-ike-station", "planet-to-far-moon", () => S(Pad(), Stop.Station("I", "Ike", 50e3)));
            Add("kerbin-duna-orbit-ike", "planet-to-far-moon", () => S(Pad(), Low("Duna", 80e3, 3), Low("Ike", 30e3, 2)));
            Add("kerbin-tylo-direct-landing", "planet-to-far-moon", () => S(Pad(), Down("Tylo")));
            Add("kerbin-gilly-direct-landing", "planet-to-far-moon planet-to-tilted-moon", () => S(Pad(), Down("Gilly")));
            Add("mun-station-ike-station", "moon-to-planet planet-to-far-moon", () => S(Stop.Station("M", "Mun", 50e3), Stop.Station("I", "Ike", 50e3)));

            // 12 to 15: passes, burns on the way, round trips, long waits.
            Add("kerbin-past-mun-duna", "past-a-moon", () => S(Pad(), Stop.FlyBy("Mun", 20e3), Low("Duna", 80e3, 2)));
            Add("kerbin-tilted-past-mun-duna", "past-a-moon", () => S(Pad(), Stop.Orbit("Kerbin", 90e3, 2, inc: 12.0), Stop.FlyBy("Mun", 20e3), Low("Duna", 80e3, 2)));
            // The lowest point of the orbit before the burn is in the air: no orbit to go on in until the Mun is met.
            Add("kerbin-climb-past-mun-duna", "past-a-moon", () => S(Pad(), Stop.Orbit("Kerbin", 59e3, 0.7, inc: 12.0), Stop.FlyBy("Mun", 20e3), Low("Duna", 80e3, 2)));
            Add("kerbin-duna-burn-round-the-sun", "burn-round-the-sun", () => S(Pad(), Stop.Orbit("Sun", 17e9, 0.1), Low("Duna", 80e3, 2)));
            Add("kerbin-jool-burn-round-the-sun", "burn-round-the-sun", () => S(Pad(), Stop.Orbit("Sun", 30e9, 0.1), Low("Jool", 1000e3, 2)));
            Add("kerbin-sun-orbit", "fits-no-rule", () => S(Pad(), Stop.Orbit("Sun", 16e9, 0.2)));
            Add("sun-orbit-duna-orbit-jool", "fits-no-rule", () => S(Stop.Orbit("Sun", 16e9, 0.2), Low("Duna", 80e3, 5), Low("Jool", 1000e3, 2)));
            Add("sun-orbit-duna-orbit-sun-orbit", "fits-no-rule", () => S(Stop.Orbit("Sun", 16e9, 0.2), Low("Duna", 80e3, 5), Stop.Orbit("Sun", 25e9, 0.2)));
            Add("sun-orbit-duna", "fits-no-rule", () => S(Stop.Orbit("Sun", 16e9, 0.2), Low("Duna", 80e3, 2)));
            Add("kerbin-past-eve-moho", "fits-no-rule", () => S(Pad(), Stop.FlyBy("Eve", 120e3), Low("Moho", 50e3, 2)));
            // A big burn on the way round the Sun, far from any planet, after a pass.
            Add("kerbin-past-eve-burn-moho", "fits-no-rule", () => S(Pad(), Stop.FlyBy("Eve", 120e3), Stop.BurnOnTheWay("Sun", 1100.0, 0.5), Low("Moho", 50e3, 2)));
            Add("kerbin-past-eve-burn-duna", "fits-no-rule", () => S(Pad(), Stop.FlyBy("Eve", 120e3), Stop.BurnOnTheWay("Sun", 840.0, 0.4), Low("Duna", 80e3, 2)));
            Add("kerbin-past-eve-duna-airbrake-ike", "fits-no-rule", () => S(Pad(), Stop.FlyBy("Eve", 120e3), Stop.AirBrake("Duna", 15e3, 2000e3), Low("Ike", 30e3, 2)));
            Add("kerbin-past-ike-duna-landing", "planet-to-planet", () => S(Pad(), Stop.FlyBy("Ike", 20e3), Down("Duna")));
            Add("kerbin-past-ike-duna-ground-and-back", "fits-no-rule", () => S(Pad(), Stop.FlyBy("Ike", 20e3), Down("Duna"), Down("Kerbin")));
            Add("kerbin-past-ike-duna-base", "planet-to-planet", () => S(Pad(), Stop.FlyBy("Ike", 20e3), Stop.AtBase("Duna Base", "Duna")));
            // Half a year at the first base: a run of 2.2e7 s with a launch window every 1.96e7 s, so two ships are under way at once.
            Add("kerbin-past-ike-two-duna-bases", "long-wait", () => S(Pad(), Stop.FlyBy("Ike", 20e3), Stop.AtBase("Duna Base", "Duna", waitSeconds: 1.6e7), Stop.AtBase("Second Duna Base", "Duna", 10.0, 30.0)));
            // Thirty laps of a level orbit before the landing.
            Add("kerbin-duna-laps-landing", "planet-to-planet", () => S(Pad(), Low("Duna", 100e3, 30), Down("Duna")));
            Add("kerbin-past-ike-duna-laps-landing", "planet-to-planet", () => S(Pad(), Stop.FlyBy("Ike", 20e3), Low("Duna", 100e3, 30), Down("Duna")));
            Add("kerbin-past-ike-duna-laps-base", "planet-to-planet", () => S(Pad(), Stop.FlyBy("Ike", 20e3), Low("Duna", 100e3, 30), Stop.AtBase("Duna Base", "Duna")));
            Add("duna-past-mun-kerbin-laps-landing", "fits-no-rule", () => S(Down("Duna"), Stop.FlyBy("Mun", 50e3), Low("Kerbin", 150e3, 30), Down("Kerbin")));
            Add("duna-past-mun-kerbin-landing", "fits-no-rule", () => S(Down("Duna"), Stop.FlyBy("Mun", 20e3), Down("Kerbin")));
            Add("duna-past-minmus-kerbin-landing", "planet-to-planet", () => S(Down("Duna"), Stop.FlyBy("Minmus", 20e3), Down("Kerbin")));
            Add("duna-past-minmus-mun-kerbin-landing", "fits-no-rule", () => S(Down("Duna"), Stop.FlyBy("Minmus", 20e3), Stop.Orbit("Kerbin", 500e3, 2), Stop.FlyBy("Mun", 20e3), Down("Kerbin")));
            Add("duna-orbit-past-ike-kerbin-landing", "past-a-moon", () => S(Low("Duna", 80e3, 2), Stop.FlyBy("Ike", 20e3), Down("Kerbin")));
            Add("kerbin-past-tylo-laythe", "fits-no-rule", () => S(Pad(), Stop.FlyBy("Tylo", 50e3), Low("Laythe", 80e3, 2)));
            Add("kerbin-duna-and-back", "fits-no-rule", () => S(Pad(), Down("Duna"), Down("Kerbin")));
            Add("kerbin-duna-orbit-and-back", "fits-no-rule", () => S(Pad(), Low("Duna", 80e3, 3), Down("Kerbin")));
            Add("kerbin-duna-station-and-back", "fits-no-rule planet-to-planet", () => S(Pad(), Stop.Station("D", "Duna", 100e3), Down("Kerbin")));
            Add("kerbin-duna-long-stay-and-back", "fits-no-rule", () => S(Pad(), Down("Duna", 4e7), Down("Kerbin")));
            Add("kerbin-ike-ground-and-back", "fits-no-rule", () => S(Pad(), Down("Ike"), Down("Kerbin")));
            Add("kerbin-vall-ground-and-back", "fits-no-rule", () => S(Pad(), Down("Vall"), Down("Kerbin")));
            Add("kerbin-eve-orbit-duna-ground-and-back", "fits-no-rule", () => S(Pad(), Low("Eve", 150e3, 3), Down("Duna"), Down("Kerbin")));
            Add("kerbin-eve-orbit-duna-orbit-and-back", "fits-no-rule", () => S(Pad(), Low("Eve", 150e3, 3), Low("Duna", 80e3, 3), Down("Kerbin")));
            Add("kerbin-vall-orbit-and-back", "fits-no-rule", () => S(Pad(), Low("Vall", 50e3, 5), Down("Kerbin")));
            Add("kerbin-duna-orbit-sun-orbit", "fits-no-rule", () => S(Pad(), Low("Duna", 80e3, 5), Stop.Orbit("Sun", 25e9, 0.2)));
            Add("kerbin-past-duna-jool", "planet-to-planet", () => S(Pad(), Stop.FlyBy("Duna", 20e3), Low("Jool", 2000e3, 2)));
            Add("kerbin-past-duna-dres", "planet-to-planet", () => S(Pad(), Stop.FlyBy("Duna", 20e3), Low("Dres", 50e3, 2)));
            Add("kerbin-orbit-long-wait-station", "long-wait", () => S(Pad(), Low("Kerbin", 100e3, 40), Stop.Station("A", "Kerbin", 200e3)));
            Add("kerbin-station-long-stay", "long-wait next-station", () => S(Stop.Station("A", "Kerbin", 150e3), Stop.Station("B", "Kerbin", 400e3, waitSeconds: 216000.0), Stop.Station("C", "Kerbin", 700e3)));
            Add("mun-long-stay-and-back", "long-wait", () => S(Pad(), Down("Mun", 432000.0), Down("Kerbin")));

            AddExamples();
            AddTours();
            AddByWayOfAMoon();
            AddEachStop();
            AddLongWaits();
            AddStationFirst();
        }
    }
}
