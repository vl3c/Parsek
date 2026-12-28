using System;
using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// What a tour (<see cref="TourPlan"/>) asks of one body. All states are in the frame orbits are stored
    /// in (z = the pole, x = <c>Planetarium.right</c>), which does not turn with the game, so an answer
    /// depends on the elements and the time alone.
    /// </summary>
    internal sealed class TourBody
    {
        internal string Name;
        /// <summary>The body it goes round, null for the root of the system.</summary>
        internal string Parent;
        internal double Mu, SoiRadius;
        /// <summary>From here on out an orbit is clear of its air and its mountains.</summary>
        internal double ClearRadius;
        /// <summary>How long one turn against the stars takes; negative on a body that spins backwards, 0 or
        /// NaN on one that does not spin.</summary>
        internal double DaySeconds;
        internal double InitialRotationDeg;
        /// <summary>Its orbit round <see cref="Parent"/>; the default on the root.</summary>
        internal TwoBodyOrbit Orbit;

        /// <summary>One lap; of a ship on an open orbit that of a circle as far out as its lowest point.</summary>
        internal double LapSeconds => Orbit.IsElliptic ? Orbit.Period
            : 2.0 * Math.PI * Math.Sqrt(Math.Pow(Orbit.PeriapsisRadius, 3.0) / Orbit.GravitationalParameter);

        internal double MeanRadius => Orbit.IsElliptic ? Orbit.SemiMajorAxis : Orbit.PeriapsisRadius;

        /// <summary>True when a flight that meets it at one place of its lap also meets it, turned, at any other: how far
        /// out and how high it stands changes by less than its own space reaches.</summary>
        internal bool StandsAlikeAllRound => StraysBy < SoiRadius;

        /// <summary>How far apart, at most, two places of its lap are in height over the planet and over its equator, in m.</summary>
        internal double StraysBy
        {
            get
            {
                StateAt(Orbit.Epoch, out Vector3d position, out Vector3d velocity);
                Vector3d pole = Vector3d.Cross(position, velocity).normalized;
                double tilt = Math.Sqrt(pole.x * pole.x + pole.y * pole.y);
                return 2.0 * Orbit.SemiMajorAxis * (Orbit.Eccentricity + tilt);
            }
        }

        internal void StateAt(double ut, out Vector3d position, out Vector3d velocity)
            => Orbit.GetStateAtUT(ut, out position, out velocity);

        /// <summary>How far round its ground stands, degrees, not wrapped.</summary>
        internal double GroundAngleDeg(double ut)
            => InitialRotationDeg + (DaySeconds != 0.0 && !double.IsNaN(DaySeconds) ? 360.0 * (ut / DaySeconds) : 0.0);
    }

    /// <summary>The bodies of the game a tour runs in, by name; null for one that is not there.</summary>
    internal interface ITourBodies
    {
        TourBody Find(string name);
        /// <summary>The world the Space Center is on.</summary>
        string HomeName { get; }
    }

    /// <summary>Remembers what another answered: a search asks for the same few bodies many thousand times.</summary>
    internal sealed class TourBodyMemo : ITourBodies
    {
        private readonly ITourBodies from;
        private readonly Dictionary<string, TourBody> known = new Dictionary<string, TourBody>(StringComparer.Ordinal);

        internal TourBodyMemo(ITourBodies from) { this.from = from; }

        /// <summary>The game's bodies themselves, which may know more of them.</summary>
        internal ITourBodies Source => from;

        public string HomeName => from.HomeName;

        /// <summary>Adds a station that goes round the root like a planet (<see cref="TourStation.Body"/>).</summary>
        internal void Add(TourBody station) => known[station.Name] = station;

        /// <summary>The year the waits are counted in: a lap of the home world, or of the planet it is a moon of, round the
        /// root. NaN when there is none.</summary>
        internal double HomeYearSeconds()
        {
            TourBody home = Find(HomeName);
            for (TourBody parent; home != null && (parent = Find(home.Parent)) != null; home = parent)
                if (parent.Parent == null)
                    return home.LapSeconds;
            return double.NaN;
        }

        public TourBody Find(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            if (!known.TryGetValue(name, out TourBody body))
                known[name] = body = from.Find(name);
            return body;
        }
    }
}
