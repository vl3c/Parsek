using System;

namespace Parsek.Reaim
{
    /// <summary>
    /// The moon that a piece of a flight past other planets comes to or leaves, where the piece, turned as a whole, does not
    /// lead to it: the coasts to and from it are aimed at where it is (<see cref="IMoonAim"/>). Where the moon alone says when
    /// the piece is flown, that is when it stands over the turned way. Where its ground or a station round it says so, the moon
    /// may then be a little on or behind.
    /// </summary>
    internal sealed class TourMoonAim
    {
        internal string Moon { get; }
        // The coasts on a piece turned by some angle, by how much later than recorded each recorded time is flown; null for
        // that: when the moon stands over the turned way, which is the same in every launch.
        private readonly Func<Func<double, double>, double, IMoonWindowAim> coasts;
        private readonly IMoonWindowAim overTheWay;
        private readonly Func<double, double> clockDegrees, pathDegrees;
        // A search asks one turn at hundreds of times in a row.
        private double askedTurnDeg = double.NaN, askedClockDeg;

        /// <summary>False where the burns on the coasts say nothing about which launch flies: the ship makes them whatever they cost.</summary>
        internal bool LimitsTheLaunch { get; }

        /// <param name="clockDegrees">How far the moon goes on in its lap until it stands over a way turned by so much.</param>
        /// <param name="pathDegrees">The other way round.</param>
        internal TourMoonAim(string moon, bool atItsOwnTime, Func<Func<double, double>, double, IMoonWindowAim> coasts, Func<double, double> clockDegrees, Func<double, double> pathDegrees,
            bool limitsTheLaunch = true)
        {
            LimitsTheLaunch = limitsTheLaunch;
            Moon = moon;
            this.coasts = coasts;
            overTheWay = atItsOwnTime ? null : coasts(null, 0.0);
            this.clockDegrees = clockDegrees;
            this.pathDegrees = pathDegrees;
        }

        /// <summary>The coasts of a launch that flies <paramref name="piece"/> with its anchor at <paramref name="anchorUT"/>.</summary>
        /// <param name="moreAtTheMoonDeg">By how much more than the piece what is flown at the moon is turned.</param>
        internal IMoonWindowAim CoastsOf(TourPiece piece, double anchorUT, double moreAtTheMoonDeg = 0.0)
            => moreAtTheMoonDeg == 0.0 && overTheWay != null ? overTheWay : coasts(overTheWay != null ? (Func<double, double>)null : ut => anchorUT + piece.PlayedSinceAnchor(ut) - ut, moreAtTheMoonDeg);

        // So few places of the moon's lap are looked at: each is a way of its own to work out.
        private const int PlacesLookedAt = 24;

        /// <summary>The share of the moon's lap in which a turned <paramref name="piece"/> reaches it with a burn a ship may make. Pure.</summary>
        internal double ShareInReach(TourPiece piece)
        {
            int inReach = 0;
            for (int i = 0; i < PlacesLookedAt; i++)
                if (CoastsOf(piece, piece.AnchorUT).Meets(TurnFor(i, PlacesLookedAt)))
                    inReach++;
            return (double)inReach / PlacesLookedAt;
        }

        /// <summary>How far the moon has still to go, in degrees of its lap, <paramref name="laterSeconds"/> later than
        /// recorded. Pure.</summary>
        internal double LagDeg(double turnDeg, double laterSeconds, double lapSeconds)
        {
            if (turnDeg != askedTurnDeg)
            {
                askedClockDeg = clockDegrees(turnDeg);
                askedTurnDeg = turnDeg;
            }
            return OrbitArrivalTurn.Wrap180(askedClockDeg - 360.0 * Math.IEEERemainder(laterSeconds / lapSeconds, 1.0));
        }

        /// <summary>The turn that leads to the moon where it is <paramref name="laterSeconds"/> later than recorded, in (-180, 180]. Pure.</summary>
        internal double TurnFor(double laterSeconds, double lapSeconds) => pathDegrees(360.0 * Math.IEEERemainder(laterSeconds / lapSeconds, 1.0));
    }
}
