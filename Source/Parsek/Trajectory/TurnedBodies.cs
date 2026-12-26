using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>The bodies whose recorded orbits a turned window turns at one end of the flight: a planet
    /// and, on a flight that starts at one of its moons or ends at one, that moon; one that ends at several names the
    /// others too. A launch of a tour turns those
    /// of every body but the one its arcs go round (<see cref="AllBut"/>). A default value turns nothing. A
    /// body's name alone reads as that body and no moon.</summary>
    internal struct TurnedBodies
    {
        public string Planet;
        public string Moon;
        public string AllBut;
        /// <summary>How many degrees further the orbits round the moon are turned than the planet's.</summary>
        public double MoonExtraDegrees;
        /// <summary>The moon <see cref="Moon"/> goes round, on a flight that starts or ends at a moon of a moon;
        /// else null.</summary>
        public string OuterMoon;
        /// <summary>The same as <see cref="MoonExtraDegrees"/>, round <see cref="OuterMoon"/>.</summary>
        public double OuterExtraDegrees;
        /// <summary>The other moons of a flight that ends at several, each with its own such degrees; null for
        /// none.</summary>
        public KeyValuePair<string, double>[] OtherMoons;
        /// <summary>What the orbits are turned about when that is not each body's pole: the normal of the tilted orbit
        /// of the station an arrival is timed to; else null.</summary>
        public LaunchTurnAxis Axis;
        /// <summary>By body, how the trajectory hands out everything flown round it already turned into the orbit of a
        /// station there (<c>MoonTurn.TiltsOf</c>), before the path's own turn about the pole; null for nothing. A reader of
        /// the recording itself adds it (<c>LoopTurnBack.AsHandedOut</c>). No part of <see cref="Covers"/>.</summary>
        public IReadOnlyDictionary<string, ITiltedTurn> Tilts;

        internal TurnedBodies(
            string planet, string moon, double moonExtraDegrees = 0.0, string outerMoon = null, double outerExtraDegrees = 0.0,
            KeyValuePair<string, double>[] otherMoons = null)
        {
            Planet = planet;
            Moon = moon;
            AllBut = null;
            MoonExtraDegrees = moonExtraDegrees;
            OuterMoon = outerMoon;
            OuterExtraDegrees = outerExtraDegrees;
            OtherMoons = otherMoons;
            Axis = null;
            Tilts = null;
        }

        /// <summary>Every body but <paramref name="body"/>.</summary>
        internal static TurnedBodies Except(string body) => new TurnedBodies { AllBut = body };

        internal bool IsNone => string.IsNullOrEmpty(Planet) && AllBut == null;

        internal bool Covers(string bodyName)
            => !string.IsNullOrEmpty(bodyName)
                && ((AllBut != null && !string.Equals(bodyName, AllBut, StringComparison.Ordinal))
                    || string.Equals(bodyName, Planet, StringComparison.Ordinal)
                    || string.Equals(bodyName, Moon, StringComparison.Ordinal)
                    || string.Equals(bodyName, OuterMoon, StringComparison.Ordinal)
                    || IndexOfOther(bodyName) >= 0);

        /// <summary>The turn on <paramref name="bodyName"/> where the planet's orbits are turned by
        /// <paramref name="turnDeg"/>.</summary>
        internal double DegreesOn(string bodyName, double turnDeg)
        {
            if (string.Equals(bodyName, Moon, StringComparison.Ordinal))
                return turnDeg + MoonExtraDegrees;
            if (OuterMoon != null && string.Equals(bodyName, OuterMoon, StringComparison.Ordinal))
                return turnDeg + OuterExtraDegrees;
            int other = IndexOfOther(bodyName);
            return other < 0 ? turnDeg : turnDeg + OtherMoons[other].Value;
        }

        /// <summary>The same bodies where the planet's orbits are turned <paramref name="degrees"/> further and those
        /// round the moons are not.</summary>
        internal TurnedBodies MoonsTurnedLess(double degrees)
        {
            TurnedBodies t = this;
            t.MoonExtraDegrees -= degrees;
            t.OuterExtraDegrees -= degrees;
            t.OtherMoons = OtherMoons == null ? null
                : Array.ConvertAll(OtherMoons, m => new KeyValuePair<string, double>(m.Key, m.Value - degrees));
            return t;
        }

        private int IndexOfOther(string bodyName)
        {
            for (int i = 0; OtherMoons != null && i < OtherMoons.Length; i++)
                if (string.Equals(OtherMoons[i].Key, bodyName, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        public static implicit operator TurnedBodies(string body) => new TurnedBodies(body, null);
    }
}
