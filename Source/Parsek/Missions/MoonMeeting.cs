using System;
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
    // (StationOverhead), once per lap of the station. What the wait has to be follows from it (LowOrbitMeeting).
    //
    // A flight to several moons is met at all of its stations by the one arrival: there the moons' own steps
    // (MoonTour.StationClock) stand for the passes of the one station.
    //
    // A flight that leaves nothing on the planet's ground needs no wait: it leaves when it has to arrive.
    // Nothing here names a body or knows a route. Pure.
    internal sealed class MoonMeeting : LowOrbitMeeting
    {
        // A launch is moved until the station stands at the meeting point to this many seconds.
        private const double SettledSeconds = 1e-5;
        private const int SettleSteps = 8;
        // The passes of about a year at the slowest useful station are asked for one that can be flown.
        private const int StepsProbed = 4096;
        private const int StepsWanted = 64;

        private readonly MoonTurn moon;
        // What the arrivals are timed to: the station's passes, or the moon's own steps on a flight to several.
        private readonly ITurnedLaunchGrid station;

        internal MoonTurn Moon => moon;

        /// <summary>The share of the station's passes a launch can be taken on, of those asked (0 to 1).</summary>
        internal double UsableShare { get; private set; }

        private MoonMeeting(
            MoonTurn moon, ITurnedLaunchGrid station, LowOrbitWait lowOrbit, double planetDaySeconds, LowOrbitCompanions companions)
            : base(lowOrbit, planetDaySeconds, companions)
        {
            this.moon = moon;
            this.station = station;
            PeriodSeconds = station.PeriodSeconds;
            BiasSeconds = station.BiasSeconds;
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
            var meeting = new MoonMeeting(moon, station, lowOrbit, planetDaySeconds, companions);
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

        // False when the station passes too far off or the moon is out of reach.
        protected override bool TryReadArrival(long step, out double arrives, out double leftover)
        {
            arrives = step * PeriodSeconds - BiasSeconds;
            leftover = double.NaN;
            for (int i = 0; i < SettleSteps; i++)
            {
                leftover = station.LeftoverOrNaN(arrives);
                if (double.IsNaN(leftover))
                    return false;
                if (Math.Abs(leftover) <= SettledSeconds)
                    break;
                arrives -= leftover;
            }
            return Math.Abs(leftover) <= SettledSeconds && !double.IsNaN(moon.LeftoverOrNaN(arrives));
        }

        protected override double TurnForArrival(double arrivesAfterSeconds) => moon.TurnRadians(arrivesAfterSeconds);

        /// <summary>How the station passes an arrival <paramref name="offsetSeconds"/> after the recorded one.</summary>
        public override bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
            => station.TryReadPass(offsetSeconds, out leftoverSeconds, out missMeters);

        public override double LeftoverOrNaN(double offsetSeconds)
            => double.IsNaN(moon.LeftoverOrNaN(offsetSeconds)) ? double.NaN : station.LeftoverOrNaN(offsetSeconds);

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "station=[" + (ReferenceEquals(moon, station) ? "every one" : station.ToString()) + "] moon=[" + moon + "] low orbit=[" + (LowOrbit == null ? "none needed" : LowOrbit + ", " + Companions)
                + "] flown=" + UsableShare.ToString("F3", ic);
        }
    }
}
