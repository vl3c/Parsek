namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that dock with a station of the planet they start from, go on to another one, a moon or another planet, and come home.</summary>
    internal static partial class ForgedFlights
    {
        private static void AddStationFirst()
        {
            const string Home = "planet-to-own-moon ground-to-station next-station fits-no-rule";
            Add("kerbin-station-mun-ground-same-station", Home,
                () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Down("Mun"), Stop.Again("K")));
            // A route is told the station it delivers to last: the dock back at the first one lies between.
            Add("kerbin-station-mun-ground-same-station-and-another", Home,
                () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Down("Mun"), Stop.Again("K"), Stop.Station("L", "Kerbin", 350e3)));
            // Twice at a station of the Mun with a trip to Kerbin between: that one turns with the Mun, both docks are one stop.
            Add("mun-station-low-orbit-same-station-kerbin-station", Home,
                () => S(Pad(), Stop.Station("M", "Mun", 60e3), Stop.Orbit("Kerbin", 300e3, 2.0), Stop.Again("M"), Stop.Station("K", "Kerbin", 200e3)));
            Add("kerbin-station-mun-station-low-orbit-same-station", Home,
                () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Stop.Station("M", "Mun", 60e3), Stop.Orbit("Kerbin", 300e3, 2.0), Stop.Again("M")));
            // Docked at the start: a loop counted the first station twice, as its start and as the dock back at it.
            Add("docked-kerbin-station-mun-station-same-station-and-another", Home + " station-to-station",
                () => S(Stop.Station("K", "Kerbin", 200e3), Stop.Station("M", "Mun", 60e3), Stop.Again("K"), Stop.Station("L", "Kerbin", 350e3)));
            // Its first station tilted: a path is not turned with that one, the ship waits docked for whole laps of it.
            Add("docked-tilted-kerbin-station-mun-station-same-station-and-another", Home + " station-to-station",
                () => S(Stop.Station("K", "Kerbin", 200e3, 5.0), Stop.Station("M", "Mun", 60e3), Stop.Again("K"), Stop.Station("L", "Kerbin", 360e3, 5.0)));
            // The same on the way out, from the ground: it waits at both, a tilted one is over the launch site as recorded about once a day.
            Add("kerbin-ground-two-tilted-stations-mun-station", "ground-to-station next-station planet-to-own-moon",
                () => S(Pad(), Stop.Station("K", "Kerbin", 150e3, 5.0), Stop.Station("L", "Kerbin", 300e3, 5.0), Stop.Station("M", "Mun", 60e3)));
            // The same as from the ground, begun in a low orbit: it has no start station of its own.
            Add("low-orbit-kerbin-station-mun-ground-same-station-and-another", Home + " station-to-station",
                () => S(Stop.Orbit("Kerbin", 100e3, 2.0), Stop.Station("K", "Kerbin", 200e3), Down("Mun"), Stop.Again("K"), Stop.Station("L", "Kerbin", 350e3)));
            Add("kerbin-station-duna-ground-and-back", Home, () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Down("Duna"), Down("Kerbin")));
            Add("kerbin-station-duna-ground-kerbin-second-station", Home,
                () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Down("Duna"), Stop.Station("L", "Kerbin", 300e3)));
            // Back at the first of two stations: it is met by turning with the planet at each station, seldom by the launch alone.
            Add("kerbin-ground-two-stations-back", "next-station ground-to-station",
                () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Stop.Station("L", "Kerbin", 350e3), Stop.Again("K")));
            // Two stations of the planet and down again: after the waits at them the landing waits for its place.
            Add("kerbin-ground-two-stations-ground", "orbit-to-landing next-station ground-to-station",
                () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Stop.Station("L", "Kerbin", 350e3), Down("Kerbin")));
            // Stations 40 km apart: it leaves more often with the turn of its launch, and then circles right after it left the first.
            Add("kerbin-ground-two-near-stations", "next-station ground-to-station",
                () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Stop.Station("L", "Kerbin", 240e3)));
            // The same begun docked at the first of the two.
            Add("kerbin-two-stations-ground", "orbit-to-landing next-station station-to-station",
                () => S(Stop.Station("K", "Kerbin", 200e3), Stop.Station("L", "Kerbin", 350e3), Down("Kerbin")));
            // Two stations and then a base: a supply run that delivers at all three, begun at a station and on the ground.
            Add("kerbin-two-stations-base", "orbit-to-landing next-station station-to-station",
                () => S(Stop.Station("K", "Kerbin", 200e3), Stop.Station("L", "Kerbin", 350e3), Stop.AtBase("G", "Kerbin")));
            Add("kerbin-ground-two-stations-base", "orbit-to-landing next-station ground-to-station",
                () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Stop.Station("L", "Kerbin", 350e3), Stop.AtBase("G", "Kerbin")));
            // Down to the planet between two of its stations, begun at a station and on the ground.
            Add("kerbin-two-stations-ground-station", "orbit-to-landing next-station station-to-station",
                () => S(Stop.Station("K", "Kerbin", 200e3), Stop.Station("L", "Kerbin", 350e3), Down("Kerbin"), Stop.Station("C", "Kerbin", 600e3)));
            Add("kerbin-ground-station-ground-station", "orbit-to-landing next-station ground-to-station",
                () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Down("Kerbin"), Stop.Station("L", "Kerbin", 350e3)));
        }
    }
}
