using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight from a planet to a station round one of its own moons (rules file section 6,
    // plan-route-catch-up-hop.md section 11).
    //
    // Three things have to fit at once: the launch site, the moon and the station. A launch site and a moon
    // stand to each other as recorded about once a day (MoonTurn), and the station is then anywhere on its
    // orbit. A ship that circled low round the planet first can wait there for a part of a lap
    // (LowOrbitWait), and that wait takes the launch site out of it: up to it the path turns with the ground,
    // after it with the moon. So the arrival alone is timed, a launch and a wait later than recorded together:
    // the path is turned to where the moon is then (MoonTurn, any time is one), and the station passes the
    // meeting point as it would on a flight over a planet that turns as slowly as the moon goes round
    // (StationOverhead), once per lap of the station. What the wait has to be follows from it.
    //
    // A flight to several moons is met at all of its stations by the one arrival: there the moons' own steps
    // (MoonTour.StationClock) stand for the passes of the one station.
    //
    // A flight that leaves nothing on the planet's ground needs no wait: it leaves when it has to arrive.
    // Nothing here names a body or knows a route. Pure.
    internal sealed class MoonMeeting : ITurnedLaunchGrid
    {
        // A launch is moved until the station stands at the meeting point to this many seconds.
        private const double SettledSeconds = 1e-5;
        private const int SettleSteps = 8;
        // The passes of about a year at the slowest useful station are asked for one that can be flown.
        private const int StepsProbed = 4096;
        private const int StepsWanted = 64;

        /// <summary>One launch: when it leaves, how long it waits in the low orbit, and what is left.</summary>
        internal struct Launch
        {
            /// <summary>The launch's delay after the recorded one, and its delay past the wait.</summary>
            public double LeavesAfterSeconds;
            public double ArrivesAfterSeconds;
            /// <summary>Null when it leaves the low orbit as recorded.</summary>
            public LadderCircling Wait;
            public double LeftoverSeconds;
        }

        private readonly MoonTurn moon;
        // What the arrivals are timed to: the station's passes, or the moon's own steps on a flight to several.
        private readonly ITurnedLaunchGrid station;
        // Null for a flight that touches nothing of the planet.
        private readonly LowOrbitWait lowOrbit;
        private readonly double groundRate;

        public double PeriodSeconds => station.PeriodSeconds;
        public double BiasSeconds => station.BiasSeconds;
        public LoopPathTurn PathTurn { get; }

        internal MoonTurn Moon => moon;
        internal LowOrbitWait LowOrbit => lowOrbit;

        /// <summary>What flies beside the ship while it waits.</summary>
        internal LowOrbitCompanions Companions { get; private set; }

        /// <summary>The share of the station's passes a launch can be taken on, of those asked (0 to 1).</summary>
        internal double UsableShare { get; private set; }

        private MoonMeeting(MoonTurn moon, ITurnedLaunchGrid station, LowOrbitWait lowOrbit, double groundRate)
        {
            this.moon = moon;
            this.station = station;
            this.lowOrbit = lowOrbit;
            this.groundRate = groundRate;
            PathTurn = lowOrbit == null ? moon.PathTurn : moon.PathTurn.From(lowOrbit.LeaveUT);
        }

        /// <summary>
        /// The launches that meet <paramref name="station"/> with the path turned to <paramref name="moon"/>,
        /// whose launches must be any time, or are <paramref name="station"/> itself. <paramref name="lowOrbit"/> is where the ship waits, null when
        /// the flight touches nothing of the planet, which turns in <paramref name="planetDaySeconds"/>.
        /// Null with <paramref name="reason"/> when no pass within reach can be flown. Pure.
        /// </summary>
        internal static MoonMeeting TryBuild(
            MoonTurn moon, ITurnedLaunchGrid station, LowOrbitWait lowOrbit, double planetDaySeconds, out string reason,
            LowOrbitCompanions companions = null)
        {
            reason = null;
            if (moon == null || station == null || (!moon.AnyTime && !ReferenceEquals(moon, station)))
                reason = "the flight cannot follow its moon at any time";
            else if (lowOrbit != null && moon.Bends != null && !(moon.Bends.FirstStartUT >= lowOrbit.LeaveUT))
                reason = "the ship is aimed at the moon before it leaves the low orbit";
            if (reason != null)
                return null;
            var meeting = new MoonMeeting(moon, station, lowOrbit, 2.0 * Math.PI / planetDaySeconds)
            {
                Companions = companions ?? LowOrbitCompanions.None,
            };
            int good = 0, asked = 0;
            long probed = moon.StepsPerSearch ?? StepsProbed;
            while (asked < probed && (asked < StepsWanted || good == 0))
                if (meeting.TryReadLaunch(asked++, out _))
                    good++;
            meeting.UsableShare = good / (double)asked;
            if (good > 0)
                return meeting;
            reason = $"no pass of the station can be flown [{meeting}]";
            return null;
        }

        /// <summary>The launch that meets the station on pass <paramref name="step"/>; false when it passes too far
        /// off, the moon is out of reach or no wait in the low orbit fits. Pure.</summary>
        internal bool TryReadLaunch(long step, out Launch launch)
        {
            launch = default;
            double arrives = step * PeriodSeconds - BiasSeconds;
            double leftover = double.NaN;
            for (int i = 0; i < SettleSteps; i++)
            {
                leftover = station.LeftoverOrNaN(arrives);
                if (double.IsNaN(leftover))
                    return false;
                if (Math.Abs(leftover) <= SettledSeconds)
                    break;
                arrives -= leftover;
            }
            if (!(Math.Abs(leftover) <= SettledSeconds) || double.IsNaN(moon.LeftoverOrNaN(arrives)))
                return false;
            launch.ArrivesAfterSeconds = launch.LeavesAfterSeconds = arrives;
            launch.LeftoverSeconds = leftover;
            if (lowOrbit == null)
                return true;
            double seconds = lowOrbit.SecondsFor(TurnToWaitFor(arrives), groundRate);
            if (!(seconds > LoopTurnBack.MinSeconds))
                return true;
            launch.LeavesAfterSeconds = arrives - seconds;
            return TryWait(launch.LeavesAfterSeconds, seconds, out launch.Wait);
        }

        /// <summary>The wait of <paramref name="seconds"/> a flight that left <paramref name="leavesAfterSeconds"/>
        /// after the recorded one flies in the low orbit. Pure.</summary>
        internal bool TryWait(double leavesAfterSeconds, double seconds, out LadderCircling wait)
        {
            wait = null;
            return lowOrbit != null
                && lowOrbit.TryMake(seconds, TurnToWaitFor(leavesAfterSeconds + seconds) + groundRate * seconds, out wait);
        }

        // How much further the moon has turned the path on such an arrival than the ground has by then.
        private double TurnToWaitFor(double arrivesAfterSeconds)
            => (moon.TurnRadians(arrivesAfterSeconds) - groundRate * arrivesAfterSeconds) % (2.0 * Math.PI);

        /// <summary>How the station passes an arrival <paramref name="offsetSeconds"/> after the recorded one.</summary>
        public bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
            => station.TryReadPass(offsetSeconds, out leftoverSeconds, out missMeters);

        public double LeftoverOrNaN(double offsetSeconds)
            => double.IsNaN(moon.LeftoverOrNaN(offsetSeconds)) ? double.NaN : station.LeftoverOrNaN(offsetSeconds);

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "station=[" + (ReferenceEquals(moon, station) ? "every one" : station.ToString()) + "] moon=[" + moon + "] low orbit=[" + (lowOrbit == null ? "none needed" : lowOrbit + ", " + Companions)
                + "] flown=" + UsableShare.ToString("F3", ic);
        }
    }
}
