namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that visit several moons of one planet, from every kind of start and to every kind of end.</summary>
    internal static partial class ForgedFlights
    {
        private static void AddTours()
        {
            const string Tour = "moon-to-moon planet-to-tilted-moon planet-to-own-moon";
            Add("minmus-ground-mun-landing", Tour, () => S(Down("Minmus"), Low("Mun", 30e3, 2), Down("Mun")));
            Add("kerbin-mun-minmus-orbit", Tour, () => S(Pad(), Low("Mun", 30e3, 2), Low("Minmus", 20e3, 2)));
            Add("kerbin-orbit-minmus-mun-landing", Tour, () => S(Low("Kerbin", 100e3, 2), Low("Minmus", 20e3, 2), Down("Mun")));
            Add("kerbin-mun-minmus-landings-and-home", Tour, () => S(Pad(), Down("Mun"), Down("Minmus"), Down("Kerbin")));
            Add("mun-minmus-mun-orbits", Tour, () => S(Low("Mun", 30e3, 2), Low("Minmus", 20e3, 2), Low("Mun", 60e3, 2)));
            Add("jool-laythe-tylo-bop-orbits", Tour, () => S(Low("Jool", 3000e3), Low("Laythe", 80e3), Low("Tylo", 50e3), Low("Bop", 30e3)));
            Add("laythe-ground-vall-landing", Tour, () => S(Down("Laythe"), Low("Vall", 50e3), Down("Vall")));
            Add("laythe-pol-orbits", Tour, () => S(Low("Laythe", 80e3), Low("Pol", 20e3)));
            Add("bop-pol-orbits", Tour, () => S(Low("Bop", 30e3), Low("Pol", 20e3)));
            Add("pol-ground-tylo-orbit", Tour, () => S(Down("Pol"), Low("Tylo", 50e3)));
            Add("tylo-vall-laythe-landing", Tour, () => S(Low("Tylo", 50e3), Low("Vall", 50e3), Low("Laythe", 80e3), Down("Laythe")));
            Get("tylo-vall-laythe-landing").TakesLevel = true;
            const string FarTour = "planet-to-far-moon moon-to-moon";
            Add("kerbin-tylo-laythe-landing", FarTour, () => S(Pad(), Low("Tylo", 50e3, 2), Low("Laythe", 80e3, 2), Down("Laythe")));
            Add("kerbin-jool-laythe-vall-orbits", FarTour, () => S(Pad(), Low("Jool", 200000e3), Low("Laythe", 80e3, 2), Low("Vall", 50e3, 2)));
            Add("kerbin-bop-tylo-landing", FarTour, () => S(Low("Kerbin", 100e3, 2), Low("Bop", 30e3, 2), Low("Tylo", 50e3, 2), Down("Tylo")));
        }
    }
}
