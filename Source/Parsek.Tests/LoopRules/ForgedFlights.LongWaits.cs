namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that never leave their planet and wait for long on the way: on the ground, docked, or lap after lap.</summary>
    internal static partial class ForgedFlights
    {
        private const double TwoHundredDays = 4.32e6, LeftInWaitsOverSeconds = 1e6;
        internal const string LeftInItsWait = "-left-and-flown-on";

        private static void AddLongWaits()
        {
            const string Long = "long-wait";
            Add("kerbin-long-low-orbit-landing", Long, () => S(Pad(), Low("Kerbin", 100e3, 2200), Down("Kerbin")));
            Add("kerbin-long-low-orbit-station", Long, () => S(Pad(), Low("Kerbin", 100e3, 2200), Stop.Station("K", "Kerbin", 200e3)));
            Add("kerbin-long-docked-landing", Long + " ground-to-station", () => S(Pad(), Stop.Station("K", "Kerbin", 200e3, waitSeconds: TwoHundredDays), Down("Kerbin")));
            Add("kerbin-long-ground-mun", Long, () => S(Pad(), Low("Kerbin", 100e3), Stop.Ground("Kerbin", 0.0, 60.0, TwoHundredDays), Down("Mun")));
            Add("kerbin-mun-long-orbit-landing", Long, () => S(Pad(), Low("Kerbin", 100e3), Low("Mun", 50e3, 1500), Down("Kerbin")));
            Add("kerbin-mun-long-ground-and-back", Long, () => S(Pad(), Low("Kerbin", 100e3), Down("Mun", TwoHundredDays), Down("Kerbin")));
            Add("kerbin-mun-long-ground-hop", Long, () => S(Pad(), Low("Kerbin", 100e3), Down("Mun", TwoHundredDays), Down("Mun")));
            Add("kerbin-mun-long-ground-mun-station", Long, () => S(Pad(), Low("Kerbin", 100e3), Down("Mun", TwoHundredDays), Stop.Station("M", "Mun", 50e3)));
            Add("kerbin-mun-long-base-kerbin-station", Long,
                () => S(Pad(), Low("Kerbin", 100e3), Stop.AtBase("Mun Base", "Mun", waitSeconds: TwoHundredDays), Stop.Station("K", "Kerbin", 200e3)));
            AddLeft("kerbin-long-low-orbit-station", Long);
            AddLeft("kerbin-long-docked-landing", Long + " ground-to-station");
            AddLeft("kerbin-mun-long-orbit-landing", Long);
            AddLeft("kerbin-mun-long-ground-and-back", Long);
            AddLeft("kerbin-mun-long-base-kerbin-station", Long);
            AddLeft("kerbin-duna-and-back", "fits-no-rule");
        }

        // The same flight in two: the player leaves the ship in its wait, and nobody records it until he flies it on.
        private static void AddLeft(string name, string sections)
        {
            Add(name + LeftInItsWait, sections, Get(name).Stops);
            entries[entries.Count - 1].IsLeftInItsWait = true;
        }
    }
}
