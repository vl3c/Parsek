using System;

namespace Parsek
{
    /// <summary>The bodies whose recorded orbits a turned window turns at one end of the flight: a planet
    /// and, on a flight that starts at one of its moons or ends at one, that moon. A default value turns
    /// nothing. A body's name alone reads as that body and no moon.</summary>
    internal struct TurnedBodies
    {
        public string Planet;
        public string Moon;

        internal TurnedBodies(string planet, string moon)
        {
            Planet = planet;
            Moon = moon;
        }

        internal bool IsNone => string.IsNullOrEmpty(Planet);

        internal bool Covers(string bodyName)
            => !string.IsNullOrEmpty(bodyName)
                && (string.Equals(bodyName, Planet, StringComparison.Ordinal)
                    || string.Equals(bodyName, Moon, StringComparison.Ordinal));

        public static implicit operator TurnedBodies(string body) => new TurnedBodies(body, null);
    }
}
