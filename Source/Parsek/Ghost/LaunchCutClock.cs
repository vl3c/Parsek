using System;

namespace Parsek
{
    /// <summary>
    /// The turn of one window of a looped flight that starts at a moon
    /// (<c>Reaim.MoonLaunchTurns</c>, todo REAIM-MOON-LAUNCH): up to the recorded instant the ship leaves
    /// the planet's SOI everything is drawn <see cref="Degrees"/> further round the planet's pole than it
    /// was recorded. The orbits are handed out turned; a recorded ground-fixed sample drawn at its recorded
    /// place in space (a body the flight only orbits) takes the turn here, as seconds of its body's spin. On
    /// a body the flight stood on, the ground itself has turned by it with the moon's orbit. Plain numbers.
    /// </summary>
    internal sealed class LaunchSideTurn
    {
        private readonly string planet, moon;
        private readonly double planetDaySeconds, moonDaySeconds;

        internal double Degrees { get; }
        /// <summary>The recorded instant the ship leaves the planet's SOI: nothing is turned from here on.</summary>
        internal double EndUT { get; }

        internal LaunchSideTurn(double degrees, double endUT,
            string planet, double planetDaySeconds, string moon, double moonDaySeconds)
        {
            Degrees = degrees;
            EndUT = endUT;
            this.planet = planet;
            this.planetDaySeconds = planetDaySeconds;
            this.moon = moon;
            this.moonDaySeconds = moonDaySeconds;
        }

        /// <summary>The longitude shift (seconds of <paramref name="bodyName"/>'s spin, positive is back)
        /// that turns a sample there forward by <see cref="Degrees"/>; 0 on any other body. Pure.</summary>
        internal double ShiftSecondsFor(string bodyName)
        {
            double day = string.Equals(bodyName, planet, StringComparison.Ordinal) ? planetDaySeconds
                : string.Equals(bodyName, moon, StringComparison.Ordinal) ? moonDaySeconds : 0.0;
            return -Degrees / 360.0 * day;
        }
    }

    /// <summary>
    /// The launch-side loiter cuts of a re-aimed loop as a function of recorded time (todo
    /// REAIM-CUT-PARKING-BURN-OFF-ORBIT; the rule and why are in GhostPlaybackLogic.LaunchCutShift.cs).
    /// One immutable object a loop unit (<c>LoopUnit.LaunchCut</c>, null on a unit with no such
    /// shift), held by the ghost state the engine stamps, so a position read at another recorded time
    /// than the one drawn (a physics tick between two frames, a gap probe) takes that time's shift.
    /// </summary>
    internal sealed class LaunchCutClock
    {
        private readonly double[] cutEnds;
        private readonly double[] cutLengths;

        /// <summary>The recorded sphere-of-influence exit: from here on nothing is shifted.</summary>
        internal double EndUT { get; }

        /// <summary>Set on the clock of a wait round a launch moon: that moon, whose recorded orbits are
        /// drawn where they stand in space on every lap (<c>LoopTurnBack.TurnedConicBody</c>). The moon
        /// turns under them through the wait, and the recorded time of a lap does not tell which lap it is.</summary>
        internal string InertialConicBody { get; set; }

        /// <summary>The window's turn, null on every unit but a moon launch that turns.</summary>
        internal LaunchSideTurn Turn { get; set; }

        /// <summary><see cref="Turn"/> when recorded time <paramref name="recordedUT"/> is before its end,
        /// else null. Pure.</summary>
        internal LaunchSideTurn TurnAt(double recordedUT)
            => Turn != null && recordedUT < Turn.EndUT ? Turn : null;

        /// <summary><paramref name="cutEnds"/> and <paramref name="cutLengths"/> are one entry a cut.
        /// Plain numbers, so the ghost state can hold this without naming the playback logic.</summary>
        internal LaunchCutClock(double[] cutEnds, double[] cutLengths, double endUT)
        {
            this.cutEnds = cutEnds;
            this.cutLengths = cutLengths;
            EndUT = endUT;
        }

        /// <summary>
        /// The body-fixed shift (seconds) of recorded time <paramref name="recordedUT"/>: minus the loiter
        /// time cut before it (a wait added at a launch moon is a cut of negative length), 0 before the first cut and from <see cref="EndUT"/> on.
        /// Pure.
        /// </summary>
        internal double ShiftAt(double recordedUT)
        {
            // The negated comparison also refuses a NaN time.
            if (!(recordedUT < EndUT))
                return 0.0;
            double removed = 0.0;
            for (int i = 0; i < cutEnds.Length; i++)
                if (cutEnds[i] <= recordedUT)
                    removed += cutLengths[i];
            return removed == 0.0 ? 0.0 : -removed;
        }
    }
}
