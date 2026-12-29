namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that stop at a moon of the planet they start from and go on from there to another planet.</summary>
    internal static partial class ForgedFlights
    {
        private static void AddByWayOfAMoon()
        {
            const string Way = "past-a-moon moon-to-planet planet-to-planet";
            Add("kerbin-mun-ground-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Down("Mun"), Low("Duna", 100e3)));
            Add("kerbin-direct-mun-ground-duna-orbit", Way, () => S(Pad(), Down("Mun"), Low("Duna", 100e3)));
            Add("kerbin-minmus-ground-duna-landing", Way, () => S(Pad(), Low("Kerbin", 100e3), Down("Minmus"), Low("Duna", 100e3), Down("Duna")));
            Add("kerbin-minmus-orbit-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Low("Minmus", 30e3, 2), Low("Duna", 100e3)));
            Add("kerbin-mun-station-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Stop.Station("M", "Mun", 50e3), Low("Duna", 100e3)));
            Add("kerbin-minmus-station-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Stop.Station("N", "Minmus", 30e3), Low("Duna", 100e3)));
            Add("kerbin-minmus-ground-duna-station", Way, () => S(Pad(), Low("Kerbin", 100e3), Down("Minmus"), Stop.Station("D", "Duna", 100e3)));
            Add("kerbin-minmus-base-duna-station", Way, () => S(Pad(), Low("Kerbin", 100e3), Stop.Base("Minmus", 0.0, 20.0), Stop.Station("D", "Duna", 100e3)));
            Add("kerbin-mun-ground-duna-ground-and-back", Way, () => S(Pad(), Low("Kerbin", 100e3), Down("Mun"), Down("Duna"), Down("Kerbin")));
            // The station waits for its own time and so does Minmus: the way there is not split.
            Add("kerbin-station-minmus-ground-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Stop.Station("K", "Kerbin", 200e3), Down("Minmus"), Low("Duna", 100e3)));
        }
    }
}
