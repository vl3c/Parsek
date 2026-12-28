using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The clock of a landing whose ship passes a moon of its target on the way in (docs/dev/route-and-loop-rules.md,
    /// "A turned way in"). The landing place comes first: a window whose way in is turned by psi waits until the target
    /// has turned by psi too, which it does once in every day of it.
    /// <para>A moon that goes round once in the target's day (Ike) then stands where the turned way in passes it. One
    /// with a lap of its own (Mun, Minmus, Gilly) does so for a few turns only: those at which the landing place and
    /// the moon have both come round. A window that arrives with one of them (<see cref="Turns"/>) waits for both;
    /// with any other turn it waits for the landing place alone and misses the moon.</para>
    /// Seconds, and degrees about the target's axis, from the recorded flight. Pure.
    /// </summary>
    internal sealed class PassedMoonClock
    {
        private const int WindowsKept = 64;
        // Two turns this close are one: a window is asked again by the turn it was given.
        internal const double SameTurnDeg = 1e-9;

        private readonly double daySeconds, cutSeconds, lapSeconds, withinSeconds;
        private readonly Func<double, double> clockDegreesOf, pathDegreesOf;
        private readonly Dictionary<double, List<double>> turns = new Dictionary<double, List<double>>();

        /// <summary><paramref name="cutSeconds"/> of the flight are left out between the moon and the landing.
        /// <paramref name="lapSeconds"/> is 0 for a moon that comes round with the landing place;
        /// else <paramref name="clockDegreesOf"/> and <paramref name="pathDegreesOf"/> say how far that moon goes on
        /// for a turn of the path and back (<c>MoonArrivalAim</c>), and no window waits longer than
        /// <paramref name="withinSeconds"/>.</summary>
        internal PassedMoonClock(
            double daySeconds, double cutSeconds = 0.0, double lapSeconds = 0.0, double withinSeconds = double.PositiveInfinity,
            Func<double, double> clockDegreesOf = null, Func<double, double> pathDegreesOf = null)
        {
            this.daySeconds = daySeconds;
            this.cutSeconds = cutSeconds;
            this.lapSeconds = lapSeconds;
            this.withinSeconds = withinSeconds;
            this.clockDegreesOf = clockDegreesOf;
            this.pathDegreesOf = pathDegreesOf;
        }

        /// <summary>How long a window that reaches the target's edge <paramref name="arrivalShiftSeconds"/> later than
        /// recorded waits with its way in turned by <paramref name="psiDeg"/>.</summary>
        internal double WaitSeconds(double arrivalShiftSeconds, double psiDeg)
        {
            foreach (double turn in Turns(arrivalShiftSeconds))
                if (Math.Abs(turn - psiDeg) <= SameTurnDeg)
                    return AtTheMoon(arrivalShiftSeconds).HoldSeconds(0L, turn);
            return LandingTurnHold.TurnedHoldSeconds(
                LandingTurnHold.WaitUntilAsRecorded(arrivalShiftSeconds - cutSeconds, daySeconds), psiDeg, daySeconds);
        }

        /// <summary>The turns that have both the landing place and the moon in place in such a window, the shortest
        /// wait first; none for a moon that comes round with the landing place, which any turn has there.</summary>
        internal IReadOnlyList<double> Turns(double arrivalShiftSeconds)
        {
            if (!(lapSeconds > 0.0))
                return Array.Empty<double>();
            if (turns.TryGetValue(arrivalShiftSeconds, out List<double> known))
                return known;
            if (turns.Count >= WindowsKept)
                turns.Clear();
            LandingTurnHold.Terms moon = AtTheMoon(arrivalShiftSeconds);
            List<double> found = moon.TurnsOntoItsGround(0L);
            // A window turned by exactly nothing reads as one that is not turned.
            found.RemoveAll(psi => psi == 0.0 || !(moon.HoldSeconds(0L, psi) < withinSeconds));
            return turns[arrivalShiftSeconds] = found;
        }

        // The clock of a flight that waits for the moon, with the target's own ground as what has to be there with it.
        private LandingTurnHold.Terms AtTheMoon(double arrivalShiftSeconds)
        {
            double unturned = LandingTurnHold.WaitUntilAsRecorded(arrivalShiftSeconds, lapSeconds);
            return new LandingTurnHold.Terms
            {
                FirstHoldSeconds = unturned > 0.0 ? unturned : lapSeconds,
                TargetDaySeconds = lapSeconds,
                IsMoonOrbit = true,
                GroundDaySeconds = daySeconds,
                GroundAheadSeconds = -cutSeconds,
                FirstArrivalShiftSeconds = arrivalShiftSeconds,
                ClockDegreesOf = (shift, psi) => clockDegreesOf(psi),
                PathDegreesOf = pathDegreesOf,
            };
        }
    }
}
