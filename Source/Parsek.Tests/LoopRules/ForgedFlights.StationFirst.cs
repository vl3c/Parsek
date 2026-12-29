namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that dock with a station of the planet they start from, go to a moon or another planet, and come home.</summary>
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
            Add("kerbin-station-duna-ground-and-back", Home, () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Down("Duna"), Down("Kerbin")));
            Add("kerbin-station-duna-ground-kerbin-second-station", Home,
                () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Down("Duna"), Stop.Station("L", "Kerbin", 300e3)));
        }
    }
}
