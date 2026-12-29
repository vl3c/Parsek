using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The systems with bigger planets that the rules are held to (todo RESCALED-SYSTEMS-SUPPORT), and the forged flights flown in
    /// them: those of <see cref="ForgedFlights"/>, the stock system's, with their orbits raised as the planets are, and for JNSQ some
    /// between bodies stock does not have. A name is <c>SYSTEM:FLIGHT</c>.
    /// </summary>
    internal static class RescaledFlights
    {
        internal const string TwoAndAHalf = "2.5x", Ten = "10x", Jnsq = "jnsq";

        internal static readonly string[] Systems = { TwoAndAHalf, Ten, Jnsq };

        private static readonly List<ForgedFlights.Entry> own = new List<ForgedFlights.Entry>();

        internal static LoopWorld World(string system, double zupAngleDeg = 0.0)
        {
            switch (system)
            {
                case TwoAndAHalf: return RescaledTable.World(RescaledTable.TwoAndAHalf, zupAngleDeg);
                case Ten: return RescaledTable.World(RescaledTable.Ten, zupAngleDeg);
                case Jnsq: return JnsqTable.World(zupAngleDeg);
                default: throw new ArgumentException("no such system " + system);
            }
        }

        internal static string SystemOf(string name) => name.Substring(0, name.IndexOf(':'));

        /// <summary>The flight with the stops it has in its system.</summary>
        internal static ForgedFlights.Entry Get(string name)
        {
            string system = SystemOf(name), flight = name.Substring(system.Length + 1);
            ForgedFlights.Entry e = own.Find(x => x.Name == name);
            if (e != null)
                return e;
            ForgedFlights.Entry stock = ForgedFlights.Get(flight);
            return new ForgedFlights.Entry { Name = name, Sections = stock.Sections, Stops = () => stock.Stops().Select(s => In(system, s)).ToArray() };
        }

        internal static ForgedFlight Make(LoopWorld world, string name)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Get(name).Stops());
            f.Name = name;
            return f;
        }

        // Orbits and passes are raised as the planets are: a height given for stock would be inside the air. Air is not that much
        // higher, and a pass through it goes a third higher.
        private static Stop In(string system, Stop s)
        {
            double larger = system == Ten ? 10.0 : 2.5;
            switch (s.Kind)
            {
                case StopKind.Orbit:
                case StopKind.Station:
                case StopKind.FlyBy:
                    s.Altitude *= larger;
                    break;
                case StopKind.AirBrake:
                    s.Altitude *= 1.3;
                    s.Ecc *= larger; // the height it leaves the air for
                    break;
            }
            if (system == Jnsq && s.Kind == StopKind.Ground && s.Body == "Kerbin" && s.Lon == StockKscLon)
            {
                s.Lat = KscLat;
                s.Lon = KscLon;
            }
            s.Times = null;
            return s;
        }

        private static void Add(string name, string sections, params Func<Stop>[] stops) => own.Add(new ForgedFlights.Entry
        {
            Name = Jnsq + ":" + name, Sections = sections.Split(' '), Stops = () => stops.Select(s => s()).ToArray(),
        });

        // JNSQ moves the space center.
        private const double StockKscLon = -74.5577, KscLat = 0.0, KscLon = -91.8;

        private static Func<Stop> Pad => () => Stop.Ground("Kerbin", KscLat, KscLon);
        private static Func<Stop> Down(string body) => () => Stop.Ground(body);
        private static Func<Stop> Low(string body, double altitude, double laps = 1.0) => () => Stop.Orbit(body, altitude, laps);
        private static Func<Stop> At(string name, string body, double altitude) => () => Stop.Station(name, body, altitude);

        static RescaledFlights()
        {
            Add("huygen-ground-station", "ground-to-station", Down("Huygen"), At("A", "Huygen", 250e3));
            Add("edna-dak-landing", "planet-to-own-moon planet-to-tilted-moon", Low("Edna", 60e3, 2), Low("Dak", 10e3, 2), Down("Dak"));
            Add("krel-ground-talos-landing", "moon-to-moon", Down("Krel"), Low("Talos", 60e3, 2), Down("Talos"));
            Add("riga-station-huygen-station", "moon-to-moon", At("R", "Riga", 150e3), At("H", "Huygen", 250e3));
            Add("nara-enon-landing", "planet-to-own-moon planet-to-tilted-moon", Low("Nara", 300e3, 2), Low("Enon", 60e3, 2), Down("Enon"));
            Add("kerbin-edna-landing", "planet-to-planet", Pad, Low("Kerbin", 200e3), Low("Edna", 40e3, 2), Down("Edna"));
            Add("kerbin-lindor-orbit", "planet-to-planet", Pad, Low("Kerbin", 200e3), Low("Lindor", 1500e3, 2));
            Add("kerbin-huygen-landing", "planet-to-far-moon", Pad, Low("Huygen", 250e3, 2), Down("Huygen"));
        }
    }
}
