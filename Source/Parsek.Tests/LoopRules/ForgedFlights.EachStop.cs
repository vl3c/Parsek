namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights near one planet with more in place than one turn at one time can do: they wait at each stop.</summary>
    internal static partial class ForgedFlights
    {
        private static void AddEachStop()
        {
            Stop M() => Stop.Station("M", "Mun", 30e3);
            Stop O() => Stop.Station("O", "Mun", 60e3);
            Stop N() => Stop.Station("N", "Minmus", 30e3);
            Stop P() => Stop.Station("P", "Minmus", 60e3);
            Add("kerbin-two-mun-stations", "planet-to-own-moon next-station", () => S(Pad(), Low("Kerbin", 100e3), M(), O()));
            Add("kerbin-two-minmus-stations", "planet-to-tilted-moon next-station", () => S(Pad(), Low("Kerbin", 100e3), N(), P()));
            Add("kerbin-mun-station-ground-station", "planet-to-own-moon next-station", () => S(Pad(), Low("Kerbin", 100e3), M(), Down("Mun"), O()));
            Add("kerbin-minmus-ground-station", "planet-to-tilted-moon ground-to-station", () => S(Pad(), Low("Kerbin", 100e3), Down("Minmus"), N()));
            Add("kerbin-two-mun-stations-mun-ground", "planet-to-own-moon next-station", () => S(Pad(), Low("Kerbin", 100e3), M(), O(), Down("Mun")));
            Add("kerbin-two-mun-stations-kerbin-station", "planet-to-own-moon next-station", () => S(Pad(), Low("Kerbin", 100e3), M(), O(), Stop.Station("K", "Kerbin", 200e3)));
            Add("mun-station-mun-station-kerbin-station", "planet-to-own-moon next-station", () => S(M(), O(), Stop.Station("K", "Kerbin", 200e3)));
            // Home by way of a low orbit, where the ship waits for the landing place or the last station.
            Add("kerbin-two-mun-stations-low-orbit-kerbin", "planet-to-own-moon next-station", () => S(Pad(), Low("Kerbin", 100e3), M(), O(), Low("Kerbin", 100e3, 2.5), Stop.Ground("Kerbin", 0.0, 60.0, 600.0)));
            Add("kerbin-two-mun-stations-low-orbit-kerbin-station", "planet-to-own-moon next-station", () => S(Pad(), Low("Kerbin", 100e3), M(), O(), Low("Kerbin", 100e3), Stop.Station("K", "Kerbin", 200e3)));
            // To both moons, straight from the one to the other.
            Add("kerbin-mun-minmus-mun-stations-home", "planet-to-own-moon moon-to-moon", () => S(Pad(), Stop.Station("M", "Mun", 50e3), N(), Stop.Station("V", "Mun", 90e3), Down("Kerbin")));
            // Its ship burns for home a minute after it leaves the tilted station.
            Add("kerbin-mun-station-tilted-station-home", "planet-to-own-moon next-station", () => S(Pad(), Stop.Station("M", "Mun", 50e3), Stop.Station("K", "Kerbin", 80e3, 25.0), Down("Kerbin")));
            Add("kerbin-station-minmus-ground-mun-station-home", "planet-to-tilted-moon moon-to-moon", () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Down("Minmus"), Stop.Station("M", "Mun", 50e3), Down("Kerbin")));
            // The two go round in different planes.
            Add("kerbin-two-mun-stations-tilted", "planet-to-own-moon next-station", () => S(Pad(), Low("Kerbin", 100e3), Stop.Station("M", "Mun", 30e3, 0), Stop.Station("O", "Mun", 60e3, 3)));
        }
    }
}
