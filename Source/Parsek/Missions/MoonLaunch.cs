using System;

namespace Parsek
{
    /// <summary>
    /// One launch of a flight between a planet and its moon, as its ships are aimed at the moon
    /// (<see cref="MoonTurn"/>): how much later than recorded it is there, and what its way out and its way
    /// home change to fit what the planet's side is tied to. The schedule and every scene that draws the launch
    /// pass the same one along, so that they agree on its orbits. Immutable.
    /// </summary>
    internal readonly struct MoonLaunch : IEquatable<MoonLaunch>
    {
        /// <summary>One of the two ways, against the path that follows the moon.</summary>
        internal readonly struct Way : IEquatable<Way>
        {
            /// <summary>How much longer than recorded the ship coasts (negative = shorter).</summary>
            public readonly double ExtraSeconds;
            /// <summary>How much further (radians) the path on the planet's side of the coast is turned than the
            /// path at the moon.</summary>
            public readonly double PlanetSideTurn;

            internal Way(double extraSeconds, double planetSideTurn)
            {
                ExtraSeconds = extraSeconds;
                PlanetSideTurn = planetSideTurn;
            }

            public bool Equals(Way other)
                => ExtraSeconds.Equals(other.ExtraSeconds) && PlanetSideTurn.Equals(other.PlanetSideTurn);

            public override bool Equals(object other) => other is Way way && Equals(way);

            public override int GetHashCode() => ExtraSeconds.GetHashCode() ^ (PlanetSideTurn.GetHashCode() * 31);
        }

        /// <summary>How much later than recorded it is at the moon.</summary>
        public readonly double OffsetSeconds;
        /// <summary>How much later still it is at the moon at the end of its way out than at the start of its way home: what
        /// it waits at the planet, where it comes back to the moon and <see cref="MoonLeg.Home"/> is flown first, or, negative,
        /// what it waits on one visit to the moon (<see cref="MoonMeeting.GroundVisit"/>). 0 for any other flight.</summary>
        public readonly double LaterSeconds;
        public readonly Way Out;
        public readonly Way Home;

        /// <summary>The time is rounded: the schedule and the drawing name a launch that is only turned by times
        /// that differ in the last digits.</summary>
        internal MoonLaunch(double offsetSeconds, Way way = default, Way home = default, double laterSeconds = 0.0)
        {
            LaterSeconds = Math.Round(laterSeconds, 3);
            OffsetSeconds = Math.Round(offsetSeconds, 3);
            Out = way;
            Home = home;
        }

        internal Way Of(MoonLeg leg) => leg == MoonLeg.Out ? Out : leg == MoonLeg.Home ? Home : default;

        /// <summary>How much later than recorded it is at the moon's end of <paramref name="leg"/>.</summary>
        internal double OffsetOf(MoonLeg leg) => leg == MoonLeg.Out ? OffsetSeconds + LaterSeconds : OffsetSeconds;

        public bool Equals(MoonLaunch other)
            => OffsetSeconds.Equals(other.OffsetSeconds) && LaterSeconds.Equals(other.LaterSeconds) && Out.Equals(other.Out) && Home.Equals(other.Home);

        public override bool Equals(object other) => other is MoonLaunch launch && Equals(launch);

        public override int GetHashCode() => OffsetSeconds.GetHashCode() ^ (LaterSeconds.GetHashCode() * 7) ^ (Out.GetHashCode() * 31) ^ (Home.GetHashCode() * 961);
    }

    /// <summary>Which part of a flight between a planet and its moon a coast is: the way to the moon first
    /// visited, the way back from the last visit, or one between two visits.</summary>
    internal enum MoonLeg : byte
    {
        Between = 0,
        Out = 1,
        Home = 2,
    }
}
