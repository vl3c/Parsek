using System;

namespace Parsek.Reaim
{
    /// <summary>
    /// The moon a flight past other planets ends at, where that moon goes round on so stretched or tilted an orbit that the
    /// last piece, turned as a whole, does not lead to it at every place of its lap (<see cref="TourBody.StandsAlikeAllRound"/>).
    /// The piece is then flown when the moon stands over the turned way, and the coast up to it is aimed at where it is
    /// (<see cref="IMoonAim"/>).
    /// </summary>
    internal sealed class TourMoonAim
    {
        internal string Moon { get; }
        /// <summary>The coasts on a piece turned by some angle; the same in every launch.</summary>
        internal IMoonWindowAim Coasts { get; }
        private readonly Func<double, double> clockDegrees;

        /// <param name="clockDegrees">How far the moon goes on in its lap until it stands over a way turned by so much.</param>
        internal TourMoonAim(string moon, IMoonWindowAim coasts, Func<double, double> clockDegrees)
        {
            Moon = moon;
            Coasts = coasts;
            this.clockDegrees = clockDegrees;
        }

        /// <summary>How far the moon has still to go, in degrees of its lap, <paramref name="laterSeconds"/> later than
        /// recorded. Pure.</summary>
        internal double LagDeg(double turnDeg, double laterSeconds, double lapSeconds)
            => OrbitArrivalTurn.Wrap180(clockDegrees(turnDeg) - 360.0 * Math.IEEERemainder(laterSeconds / lapSeconds, 1.0));
    }
}
