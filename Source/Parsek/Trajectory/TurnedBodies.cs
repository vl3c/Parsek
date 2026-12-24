using System;

namespace Parsek
{
    /// <summary>The bodies whose recorded orbits a turned window turns at one end of the flight: a planet
    /// and, on a flight that starts at one of its moons or ends at one, that moon. A launch of a tour turns those
    /// of every body but the one its arcs go round (<see cref="AllBut"/>). A default value turns nothing. A
    /// body's name alone reads as that body and no moon.</summary>
    internal struct TurnedBodies
    {
        public string Planet;
        public string Moon;
        public string AllBut;
        /// <summary>How many degrees further the orbits round the moon are turned than the planet's.</summary>
        public double MoonExtraDegrees;

        internal TurnedBodies(string planet, string moon, double moonExtraDegrees = 0.0)
        {
            Planet = planet;
            Moon = moon;
            AllBut = null;
            MoonExtraDegrees = moonExtraDegrees;
        }

        internal bool IsNone => string.IsNullOrEmpty(Planet) && AllBut == null;

        internal bool Covers(string bodyName)
            => !string.IsNullOrEmpty(bodyName)
                && ((AllBut != null && !string.Equals(bodyName, AllBut, StringComparison.Ordinal))
                    || string.Equals(bodyName, Planet, StringComparison.Ordinal)
                    || string.Equals(bodyName, Moon, StringComparison.Ordinal));

        /// <summary>The turn on <paramref name="bodyName"/> where the planet's orbits are turned by
        /// <paramref name="turnDeg"/>.</summary>
        internal double DegreesOn(string bodyName, double turnDeg)
            => MoonExtraDegrees != 0.0 && string.Equals(bodyName, Moon, StringComparison.Ordinal)
                ? turnDeg + MoonExtraDegrees : turnDeg;

        public static implicit operator TurnedBodies(string body) => new TurnedBodies(body, null);
    }
}
