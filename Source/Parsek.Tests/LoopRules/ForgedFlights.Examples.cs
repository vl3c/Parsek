namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights made for the numbered examples of the supply route simulator that no flight of the main list has the shape of:
    /// most of them end or stop at a base on the ground, where the ship docks and hands over cargo as it does at a station.
    /// <see cref="SimulatorExamplesTests"/> holds the whole table. Places on the ground are the example's own when it matters for
    /// the way down; else a base stands where the flight comes down.
    /// </summary>
    internal static partial class ForgedFlights
    {
        private static Stop At(string name, string body, double altitude) => Stop.Station(name, body, altitude);
        private static Stop Base(string body, double lat = double.NaN, double lon = double.NaN) => Stop.AtBase(body + " Base", body, lat, lon);

        private static void AddExamples()
        {
            // From the space center.
            Add("kerbin-ground-base", "long-wait ground-to-station", () => S(Pad(), Base("Kerbin", 20.0, 10.0)));
            Add("kerbin-ground-mun-base", "planet-to-own-moon", () => S(Pad(), Base("Mun")));
            Add("kerbin-ground-minmus-base", "planet-to-tilted-moon", () => S(Pad(), Base("Minmus")));
            Add("kerbin-ground-duna-base", "planet-to-planet", () => S(Pad(), Low("Kerbin", 100e3), Low("Duna", 60e3, 2), Base("Duna")));
            Add("kerbin-duna-direct-base", "planet-to-planet", () => S(Pad(), Base("Duna")));
            Add("kerbin-ground-moho-base", "planet-to-planet", () => S(Pad(), Low("Kerbin", 100e3), Low("Moho", 50e3, 2), Base("Moho")));
            Add("kerbin-moho-direct-base", "planet-to-planet", () => S(Pad(), Base("Moho")));
            Add("kerbin-ground-gilly-base", "planet-to-far-moon", () => S(Pad(), Base("Gilly")));
            Add("kerbin-ground-orbit-synchronous-station", "ground-to-station", () => S(Pad(), Low("Kerbin", 100e3), At("A", "Kerbin", 2863.33e3)));
            // By a low, round orbit to a station that seldom passes the launch site as recorded.
            Add("kerbin-ground-orbit-high-station", "ground-to-station", () => S(Pad(), Low("Kerbin", 100e3), At("A", "Kerbin", 2000e3)));
            Add("kerbin-ground-orbit-stretched-station", "ground-to-station", () => S(Pad(), Low("Kerbin", 100e3), Stop.Station("A", "Kerbin", 150e3, double.NaN, 0.21)));
            Add("kerbin-ground-orbit-tilted-station", "ground-to-station", () => S(Pad(), Low("Kerbin", 100e3), Stop.Station("A", "Kerbin", 200e3, 30.0)));
            Add("kerbin-ground-orbit-stretched-station-landing", "ground-to-station orbit-to-landing", () => S(Pad(), Low("Kerbin", 100e3), Stop.Station("A", "Kerbin", 150e3, double.NaN, 0.21), Low("Kerbin", 100e3, 2), Pad()));
            Add("kerbin-ground-orbit-mun-station", "planet-to-own-moon", () => S(Pad(), Low("Kerbin", 100e3), At("M", "Mun", 20e3)));
            Add("kerbin-duna-orbit-ike-station", "planet-to-far-moon", () => S(Pad(), Low("Duna", 80e3, 2), At("I", "Ike", 20e3)));
            Add("kerbin-ground-sun-station", "fits-no-rule", () => S(Pad(), At("S", "Sun", 16e9)));
            Add("kerbin-sun-station-and-back", "fits-no-rule", () => S(Pad(), At("S", "Sun", 16e9), Down("Kerbin")));

            // From a station or a base.
            Add("kerbin-station-landing", "orbit-to-landing", () => S(At("K", "Kerbin", 150e3), Pad()));
            Add("kerbin-station-mun-base", "planet-to-own-moon", () => S(At("K", "Kerbin", 150e3), Base("Mun")));
            Add("kerbin-station-minmus-station", "planet-to-tilted-moon", () => S(At("K", "Kerbin", 150e3), At("N", "Minmus", 20e3)));
            Add("kerbin-station-minmus-base", "planet-to-tilted-moon", () => S(At("K", "Kerbin", 150e3), Base("Minmus")));
            // Its path from Eve to Gilly is an open one.
            Add("eve-station-gilly-base", "planet-to-tilted-moon", () => S(At("E", "Eve", 110e3), Base("Gilly")));
            // Between two grounds, one of them that of a moon which turns under its ships, with no station in orbit.
            Add("eve-base-gilly-base", "planet-to-tilted-moon", () => S(Base("Eve", 5.0, 40.0), Base("Gilly")));
            Add("gilly-base-eve-base", "planet-to-tilted-moon", () => S(Base("Gilly", 5.0, 40.0), Base("Eve")));
            Add("kerbin-station-duna-base", "station-to-planet", () => S(At("K", "Kerbin", 150e3), Base("Duna")));
            Add("mun-base-mun-station", "station-to-station long-wait", () => S(Base("Mun", 10.0, 20.0), At("M", "Mun", 20e3)));
            Add("mun-station-mun-base", "station-to-station", () => S(At("M", "Mun", 20e3), Base("Mun")));
            Add("mun-station-minmus-station", "moon-to-moon", () => S(At("M", "Mun", 20e3), At("N", "Minmus", 20e3)));
            Add("minmus-base-kerbin-station", "planet-to-tilted-moon", () => S(Base("Minmus", 0.0, 10.0), At("K", "Kerbin", 150e3)));
            Add("minmus-station-duna-station", "moon-to-planet", () => S(At("N", "Minmus", 20e3), At("D", "Duna", 60e3)));
            Add("laythe-base-vall-station", "moon-to-moon", () => S(Base("Laythe", 5.0, 60.0), At("V", "Vall", 20e3)));
            Add("moho-base-kerbin-station", "station-to-planet", () => S(Base("Moho", 5.0, 40.0), At("K", "Kerbin", 150e3)));
            Add("minmus-station-kerbin-base", "planet-to-tilted-moon", () => S(At("N", "Minmus", 20e3), Low("Kerbin", 100e3, 2), Base("Kerbin", 0.0, 10.0)));
            Add("minmus-station-mun-base", "moon-to-moon", () => S(At("N", "Minmus", 20e3), Base("Mun")));
            Add("minmus-station-bop-station", "moon-to-planet", () => S(At("N", "Minmus", 20e3), At("B", "Bop", 30e3)));

            // With stops on the way.
            Add("kerbin-ground-station-mun-station", "planet-to-own-moon", () => S(Pad(), At("K", "Kerbin", 150e3), At("M", "Mun", 20e3)));
            Add("kerbin-ground-mun-station-base", "planet-to-own-moon", () => S(Pad(), At("M", "Mun", 20e3), Base("Mun")));
            Add("kerbin-ground-minmus-station-base", "planet-to-tilted-moon", () => S(Pad(), At("N", "Minmus", 20e3), Base("Minmus")));
            Add("kerbin-ground-station-mun-station-base", "planet-to-own-moon", () => S(Pad(), At("K", "Kerbin", 150e3), At("M", "Mun", 20e3), Base("Mun")));
            Add("kerbin-ground-duna-station-base", "planet-to-planet", () => S(Pad(), At("D", "Duna", 60e3), Base("Duna")));
            Add("kerbin-ground-station-duna-station-base", "station-to-planet", () => S(Pad(), At("K", "Kerbin", 150e3), At("D", "Duna", 60e3), Base("Duna")));
            Add("kerbin-ground-station-duna-station-ike-base", "planet-to-far-moon", () => S(Pad(), At("K", "Kerbin", 150e3), At("D", "Duna", 60e3), Base("Ike")));
            Add("kerbin-ground-jool-station-eeloo-station", "burn-round-the-sun", () => S(Pad(), At("J", "Jool", 3000e3), At("E", "Eeloo", 50e3)));
            // The cheapest times of its last trip stand on the edge of there being no way: a rounding error moves them by 41 s.
            Add("kerbin-ground-laythe-vall-tylo-stations", "planet-to-far-moon", () => S(Pad(), At("L", "Laythe", 70e3), At("V", "Vall", 20e3), At("T", "Tylo", 50e3).On(33711400.0, 33804000.0)));

            // The second station is tilted: on some launches its plane is not where the way from the first one can reach it.
            Add("kerbin-ground-laythe-tylo-stations", "planet-to-far-moon", () => S(Pad(), At("L", "Laythe", 70e3), Stop.Station("T", "Tylo", 40e3, 5.0)));

            // There and back.
            Add("minmus-base-kerbin-station-and-back", "planet-to-tilted-moon", () => S(Base("Minmus", 0.0, 10.0), At("K", "Kerbin", 150e3), Stop.AgainAtBase("Minmus Base")));
            // From a station to a base and back to the same station.
            Add("kerbin-station-mun-base-and-back", "planet-to-own-moon", () => S(At("K", "Kerbin", 150e3), Base("Mun"), Stop.Again("K")));
            Add("kerbin-station-minmus-base-and-back", "planet-to-tilted-moon", () => S(At("K", "Kerbin", 150e3), Base("Minmus"), Stop.Again("K")));
            Add("mun-station-mun-base-and-back", "next-station", () => S(At("M", "Mun", 50e3), Base("Mun"), Stop.Again("M")));
            Add("kerbin-station-kerbin-base-and-back", "next-station", () => S(At("K", "Kerbin", 150e3), Base("Kerbin", 0.0, 20.0), Stop.Again("K")));
            // Down from a station of the moon to a base and back up to it on one visit, then home; and the same from the ground and from a station.
            Add("mun-station-base-station-home", "next-station planet-to-own-moon", () => S(At("M", "Mun", 50e3), Base("Mun"), Stop.Again("M"), Down("Kerbin")));
            Add("kerbin-ground-mun-station-base-station-home", "planet-to-own-moon", () => S(Pad(), At("M", "Mun", 50e3), Base("Mun"), Stop.Again("M"), Down("Kerbin")));
            Add("kerbin-ground-station-mun-station-base-station", "planet-to-own-moon", () => S(Pad(), At("K", "Kerbin", 150e3), At("M", "Mun", 50e3), Base("Mun"), Stop.Again("M")));
            // The same at a moon whose ground turns under its station, and on to a station of the planet.
            Add("kerbin-ground-minmus-station-base-station-home", "planet-to-tilted-moon", () => S(Pad(), At("N", "Minmus", 50e3), Base("Minmus"), Stop.Again("N"), Down("Kerbin")));
            Add("kerbin-station-minmus-station-ground-and-back", "planet-to-tilted-moon", () => S(At("K", "Kerbin", 150e3), At("N", "Minmus", 50e3), Down("Minmus"), Stop.Again("K")));
            Add("kerbin-ground-mun-station-base-station-kerbin-station", "planet-to-own-moon", () => S(Pad(), At("M", "Mun", 50e3), Base("Mun"), Stop.Again("M"), At("K", "Kerbin", 150e3)));
            // From a station round a moon to one of the planet, and back: at 30 m/s more than the cheapest way, whose times stand on the
            // edge of there being no way.
            Add("mun-station-kerbin-station-and-back", "planet-to-own-moon", () => S(At("M", "Mun", 50e3), At("K", "Kerbin", 150e3), Stop.Again("M").On(138780.0, 168000.0)));
            Add("minmus-station-kerbin-station-and-back", "planet-to-tilted-moon", () => S(At("N", "Minmus", 50e3), At("K", "Kerbin", 150e3), Stop.Again("N")));
            // Two stations of the planet on one way.
            Add("kerbin-two-stations-mun-station", "planet-to-own-moon", () => S(At("A", "Kerbin", 150e3), At("B", "Kerbin", 300e3), At("M", "Mun", 50e3)));
            Add("kerbin-ground-two-stations-mun-station", "planet-to-own-moon", () => S(Pad(), At("A", "Kerbin", 150e3), At("B", "Kerbin", 300e3), At("M", "Mun", 50e3)));
            Add("mun-station-two-kerbin-stations", "planet-to-own-moon", () => S(At("M", "Mun", 50e3), At("A", "Kerbin", 150e3), At("B", "Kerbin", 300e3)));
            Add("kerbin-mun-base-and-back", "planet-to-own-moon", () => S(Pad(), Base("Mun"), Down("Kerbin")));
            Add("kerbin-duna-base-and-back", "fits-no-rule planet-to-planet", () => S(Pad(), Base("Duna"), Down("Kerbin")));
            Add("kerbin-duna-station-ike-base-duna-station", "station-to-planet", () => S(At("K", "Kerbin", 150e3), At("D", "Duna", 60e3), Base("Ike"), Stop.Again("D")));

            // A lander that leaves its mother ship and comes back to it.
            AddWithLander("kerbin-mun-lander-mother-ship-and-back", "fits-no-rule planet-to-own-moon", 3, 0.9, () => S(Pad(), Low("Kerbin", 90e3, 3), Low("Mun", 30e3, 3),
                Down("Mun", 3730.748285), Low("Mun", 30e3, 3), Down("Kerbin")));
            AddWithLander("kerbin-duna-lander-mother-ship", "fits-no-rule planet-to-planet", 3, 0.9, () => S(Pad(), Low("Kerbin", 90e3, 3), Low("Duna", 80e3, 5),
                Down("Duna", 203013.5002868), Low("Duna", 80e3, 3)));

            // From one station down to the ground of the same body and up again to another one.
            Add("mun-station-ground-station", "station-to-station orbit-to-landing", () => S(At("A", "Mun", 20e3), Low("Mun", 60e3, 10), Down("Mun", 3600.0), Low("Mun", 60e3, 6), At("B", "Mun", 200e3)));
            Add("mun-station-ground-station-one-lap", "station-to-station orbit-to-landing", () => S(At("A", "Mun", 20e3), Low("Mun", 60e3), Down("Mun"), Low("Mun", 60e3), At("B", "Mun", 200e3)));
            Add("mun-station-ground-station-straight-up", "station-to-station orbit-to-landing", () => S(At("A", "Mun", 20e3), Low("Mun", 60e3), Down("Mun", 3600.0), At("B", "Mun", 200e3)));
            Add("mun-high-station-ground-station", "station-to-station orbit-to-landing", () => S(At("A", "Mun", 300e3), Low("Mun", 40e3, 3), Down("Mun", 3600.0), Low("Mun", 40e3, 2), At("B", "Mun", 100e3)));
            Add("minmus-station-ground-station", "station-to-station orbit-to-landing", () => S(At("A", "Minmus", 25e3), Low("Minmus", 15e3, 3), Down("Minmus", 3600.0), Low("Minmus", 15e3, 2), At("B", "Minmus", 60e3)));
            Add("duna-station-ground-station", "station-to-station orbit-to-landing", () => S(At("A", "Duna", 100e3), Low("Duna", 60e3, 3), Down("Duna", 3600.0), Low("Duna", 60e3, 2), At("B", "Duna", 300e3)));
            Add("mun-station-ground-tilted-station", "station-to-station orbit-to-landing", () => S(At("A", "Mun", 20e3), Low("Mun", 60e3, 2), Down("Mun"), Low("Mun", 60e3, 2), Stop.Station("B", "Mun", 200e3, 20.0)));

            // From one station to another, with a tug that goes to a higher orbit on the way and docks with its ship again.
            AddWithLander("mun-two-stations-tug", "station-to-station long-wait", 2, 0.5, () => S(At("A", "Mun", 20e3), Low("Mun", 60e3, 3), Low("Mun", 150e3, 3.0780901270506),
                Low("Mun", 60e3, 10), At("B", "Mun", 200e3)));

            // From a base on the ground to a station at another planet, with no low orbit first, a part of a lap, just over one or several.
            Add("gilly-base-pol-station", "moon-to-planet planet-to-tilted-moon", () => S(Base("Gilly", 0.0, 30.0), At("P", "Pol", 10e3)));
            Add("gilly-base-part-lap-duna-station", "moon-to-planet", () => S(Base("Gilly", 0.0, 30.0), Low("Gilly", 10e3, 0.4), At("D", "Duna", 60e3)));
            Add("gilly-base-one-lap-duna-station", "moon-to-planet", () => S(Base("Gilly", 0.0, 30.0), Low("Gilly", 10e3, 1.05), At("D", "Duna", 60e3)));
            Add("gilly-base-three-laps-kerbin-station", "moon-to-planet", () => S(Base("Gilly", 0.0, 30.0), Low("Gilly", 10e3, 3), At("K", "Kerbin", 150e3)));
            Add("minmus-base-duna-station", "moon-to-planet", () => S(Base("Minmus", 0.0, 10.0), At("D", "Duna", 60e3)));
            Add("minmus-base-part-lap-eve-station", "moon-to-planet", () => S(Base("Minmus", 0.0, 10.0), Low("Minmus", 15e3, 0.4), At("E", "Eve", 120e3)));
            Add("minmus-base-one-lap-bop-station", "moon-to-planet planet-to-tilted-moon", () => S(Base("Minmus", 0.0, 10.0), Low("Minmus", 15e3, 1.05), At("B", "Bop", 30e3)));
            Add("minmus-base-three-laps-duna-station", "moon-to-planet", () => S(Base("Minmus", 0.0, 10.0), Low("Minmus", 15e3, 3), At("D", "Duna", 60e3)));

            // From a station round a moon to another planet.
            Add("ike-station-kerbin-station", "moon-to-planet", () => S(At("I", "Ike", 20e3), At("K", "Kerbin", 150e3)));
            Add("ike-tilted-station-kerbin-station", "moon-to-planet", () => S(Stop.Station("I", "Ike", 20e3, 12.0), At("K", "Kerbin", 150e3)));
            Add("mun-tilted-station-duna-station", "moon-to-planet", () => S(Stop.Station("M", "Mun", 50e3, 25.0), At("D", "Duna", 60e3)));
            Add("gilly-station-kerbin-station", "moon-to-planet", () => S(At("G", "Gilly", 10e3), At("K", "Kerbin", 150e3)));
            Add("bop-station-three-laps-kerbin-station", "moon-to-planet", () => S(At("B", "Bop", 30e3), Low("Bop", 30e3, 3), At("K", "Kerbin", 150e3)));
            Add("pol-station-duna-station", "moon-to-planet", () => S(At("P", "Pol", 10e3), At("D", "Duna", 60e3)));
            Add("bop-station-duna-station", "moon-to-planet", () => S(At("B", "Bop", 30e3), At("D", "Duna", 60e3)));
            Add("mun-base-duna-station", "moon-to-planet", () => S(Base("Mun", 10.0, 20.0), At("D", "Duna", 60e3)));
            Add("duna-base-kerbin-station", "station-to-planet", () => S(Base("Duna", 10.0, 40.0), At("K", "Kerbin", 150e3)));

            // By way of two places near home to another planet.
            Add("mun-station-ground-duna-station", "moon-to-planet", () => S(At("M", "Mun", 30e3), Down("Mun"), At("D", "Duna", 60e3)));
            Add("mun-base-station-duna-station", "moon-to-planet", () => S(Base("Mun", 0.0, 30.0), At("M", "Mun", 30e3), At("D", "Duna", 60e3)));
            Add("mun-station-kerbin-station-duna-station", "moon-to-planet", () => S(At("M", "Mun", 30e3), At("K", "Kerbin", 200e3), At("D", "Duna", 60e3)));
            Add("duna-station-ike-station-kerbin-station", "station-to-planet", () => S(At("D", "Duna", 100e3), At("I", "Ike", 59.5e3), At("K", "Kerbin", 150e3)));
            Add("minmus-station-kerbin-station-duna-station", "moon-to-planet", () => S(At("M", "Minmus", 20e3), At("K", "Kerbin", 200e3), At("D", "Duna", 60e3)));
            Add("eve-station-gilly-station-kerbin-station", "long-wait", () => S(At("E", "Eve", 150e3), At("G", "Gilly", 10e3), At("K", "Kerbin", 150e3)));

            // From home to a station round a moon of another planet and home again.
            Add("kerbin-ike-tilted-station-and-back", "fits-no-rule planet-to-far-moon", () => S(Pad(), Stop.Station("I", "Ike", 100e3, 12.0), Down("Kerbin")));

            // Past other bodies.
            Add("kerbin-past-tylo-jool-station", "fits-no-rule", () => S(Pad(), Stop.FlyBy("Tylo", 50e3), At("J", "Jool", 3000e3)));
            Add("kerbin-past-eve-duna-station", "fits-no-rule", () => S(Pad(), Stop.FlyBy("Eve", 120e3), At("D", "Duna", 60e3)));
            Add("kerbin-past-eve-burn-duna-station", "fits-no-rule", () => S(Pad(), Stop.FlyBy("Eve", 120e3), Stop.BurnOnTheWay("Sun", 840.0, 0.4), At("D", "Duna", 60e3)));
        }
    }
}
