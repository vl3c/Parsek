using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests
{
    /// <summary>KSP's own bodies for the reading of flights, from the race content table, which has them out of the game.</summary>
    internal static class FlightFactsBodies
    {
        private static readonly Dictionary<string, FlightBody> Stock = Make();

        internal static FlightBody? Of(string name)
        {
            FlightBody body;
            return Stock.TryGetValue(name, out body) ? body : (FlightBody?)null;
        }

        internal static IReadOnlyCollection<string> Names => Stock.Keys;

        private static Dictionary<string, FlightBody> Make()
        {
            RaceContentTable table;
            if (!RaceContentTables.TryGet(RaceContentTables.CurrentId, out table))
                throw new InvalidOperationException("no content table");
            Func<string, string, double> value = (planet, name) => table.World.Planets[planet][Array.IndexOf(RaceWorldValues.PlanetValues, name)];
            // The sea is the one thing the table does not say.
            var seas = new[] { "Kerbin", "Laythe", "Eve" };
            var bodies = new Dictionary<string, FlightBody>(StringComparer.Ordinal);
            foreach (string name in table.World.Planets.Keys)
            {
                string around = table.World.Places[name].Parent;
                double radius = value(name, "radius");
                bodies[name] = new FlightBody
                {
                    Name = name, Around = around.Length == 0 ? null : around, Radius = radius, GravParameter = value(name, "gravity") * 9.80665 * radius * radius,
                    RotationSeconds = value(name, "rotation"), AirHeight = value(name, "air height"), HasGround = table.World.Places[name].HasGround, HasSea = seas.Contains(name),
                };
            }
            foreach (string name in bodies.Keys.ToList())
            {
                FlightBody body = bodies[name];
                body.SphereRadius = body.Around == null ? double.PositiveInfinity
                    : value(name, "orbit") * Math.Pow(body.GravParameter / bodies[body.Around].GravParameter, 0.4);
                // Where on its way it is does not matter here, its size and shape do.
                body.Orbit = new OrbitSegment
                {
                    bodyName = body.Around, semiMajorAxis = value(name, "orbit"), eccentricity = value(name, "eccentricity"), inclination = value(name, "inclination"), endUT = 1,
                };
                bodies[name] = body;
            }
            return bodies;
        }
    }
}
