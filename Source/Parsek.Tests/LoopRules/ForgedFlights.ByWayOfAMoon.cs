namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that stop at a moon of the planet they start from and go on from there to another planet.</summary>
    internal static partial class ForgedFlights
    {
        private static void AddByWayOfAMoon()
        {
            const string Way = "past-a-moon planet-to-planet station-to-planet planet-to-own-moon planet-to-tilted-moon ground-to-station fits-no-rule";
            Add("kerbin-mun-ground-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Down("Mun"), Low("Duna", 100e3)));
            Add("kerbin-direct-mun-ground-duna-orbit", Way, () => S(Pad(), Down("Mun"), Low("Duna", 100e3)));
            Add("kerbin-minmus-ground-duna-landing", Way, () => S(Pad(), Low("Kerbin", 100e3), Down("Minmus"), Low("Duna", 100e3), Down("Duna")));
            Add("kerbin-minmus-orbit-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Low("Minmus", 30e3, 2), Low("Duna", 100e3)));
            Add("kerbin-mun-station-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Stop.Station("M", "Mun", 50e3), Low("Duna", 100e3)));
            Add("kerbin-minmus-station-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Stop.Station("N", "Minmus", 30e3), Low("Duna", 100e3)));
            // Its laps with the station begin at the dock, not before it as where it came on the station's own orbit.
            Add("kerbin-minmus-orbit-station-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Low("Minmus", 45e3), Stop.Station("N", "Minmus", 30e3), Low("Duna", 100e3)));
            Add("kerbin-minmus-ground-duna-station", Way, () => S(Pad(), Low("Kerbin", 100e3), Down("Minmus"), Stop.Station("D", "Duna", 100e3)));
            Add("kerbin-minmus-base-duna-station", Way, () => S(Pad(), Low("Kerbin", 100e3), Stop.Base("Minmus", 0.0, 20.0), Stop.Station("D", "Duna", 100e3)));
            Add("kerbin-mun-ground-duna-ground-and-back", Way, () => S(Pad(), Low("Kerbin", 100e3), Down("Mun"), Down("Duna"), Down("Kerbin")));
            // The ground of Duna turns with Ike: no time brings the two together.
            Add("duna-ground-ike-ground-kerbin-orbit", Way, () => S(Stop.Ground("Duna", 10.0, 0.0), Down("Ike"), Low("Kerbin", 100e3)));
            // It waits docked at the station until Minmus is in place, and on its ground until the window.
            Add("kerbin-station-minmus-ground-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Stop.Station("K", "Kerbin", 200e3), Down("Minmus"), Low("Duna", 100e3)));
            Add("kerbin-two-stations-duna-orbit", Way, () => S(Pad(), Stop.Station("K", "Kerbin", 150e3), Stop.Station("L", "Kerbin", 400e3), Low("Duna", 100e3)));
            Add("kerbin-two-stations-duna-station", Way, () => S(Pad(), Stop.Station("K", "Kerbin", 150e3), Stop.Station("L", "Kerbin", 400e3), Stop.Station("D", "Duna", 100e3)));
            // The two keep their distance: a launch that meets one meets both.
            Add("kerbin-two-stations-on-one-orbit-duna-station", Way, () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Stop.Station("L", "Kerbin", 200e3), Stop.Station("D", "Duna", 100e3)));
            Add("kerbin-station-mun-station-duna-orbit", Way, () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Stop.Station("M", "Mun", 50e3), Low("Duna", 100e3)));
            // The stations of Kerbin go round in two planes, one of them after the Mun.
            Add("kerbin-tilted-station-mun-station-second-station-duna-orbit", Way, () => S(Pad(), Stop.Station("K", "Kerbin", 150e3, 3.0), Stop.Station("M", "Mun", 50e3), Stop.Station("L", "Kerbin", 250e3), Low("Duna", 100e3)));
            // As recorded longer than the time between two ways to Eve, so two ships fly it in turn.
            Add("kerbin-station-mun-station-eve-station", "long-wait", () => S(Stop.Station("K", "Kerbin", 150e3), Stop.Station("M", "Mun", 50e3), Stop.Station("E", "Eve", 100e3)));
            // The first station at Duna goes round on a stretched orbit: the ship waits there in whole laps of it.
            Add("kerbin-stretched-duna-station-second-duna-station", Way, () => S(Pad(), Stop.Station("D", "Duna", 100e3, 0.0, 0.05), Stop.Station("E", "Duna", 200e3)));
            Add("kerbin-dres-station-tilted-dres-station", Way, () => S(Pad(), Stop.Station("D", "Dres", 30e3), Stop.Station("E", "Dres", 50e3, 3.0)));
            Add("kerbin-stretched-mun-station-stretched-duna-station", Way, () => S(Pad(), Stop.Station("M", "Mun", 50e3, 0.2, 0.2), Stop.Station("D", "Duna", 100e3, 0.0, 0.1)));
            Add("kerbin-station-minmus-station-duna-orbit", Way, () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Stop.Station("N", "Minmus", 30e3), Low("Duna", 100e3)));
            Add("kerbin-station-minmus-base-duna-station", Way, () => S(Pad(), Stop.Station("K", "Kerbin", 200e3), Low("Minmus", 20e3), Stop.AtBase("G", "Minmus"), Stop.Station("D", "Duna", 100e3)));
            Add("kerbin-mun-station-mun-ground-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Stop.Station("M", "Mun", 50e3), Down("Mun"), Low("Mun", 30e3), Low("Duna", 100e3)));
            // The station goes round against the turn of the Mun: its own turn and that of the ground go opposite ways.
            Add("kerbin-mun-backward-station-mun-ground-duna-orbit", Way, () => S(Pad(), Low("Kerbin", 100e3), Stop.Station("M", "Mun", 50e3, 175.0), Down("Mun"), Low("Duna", 100e3)));
        }
    }
}
