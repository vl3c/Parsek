using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>Where a flight between a planet and its moon docks first: with the station round the moon, or with one
    /// round the planet on the way out or after the way home.</summary>
    internal enum MoonDock { AtTheMoon, WayOut, WayHome }

    // The launches of a flight between a planet and a station round one of its own moons (rules file section 6,
    // plan-route-catch-up-hop.md section 11).
    //
    // A flight that meets no station at the moon is timed by the moon alone (MoonTurn's own steps), and its planet's
    // end by the station there.
    //
    // A flight to several moons is met at all of its stations by the one arrival: there the moons' own steps
    // (MoonTour.StationClock) stand for the passes of the one station.
    //
    // Three things have to fit at once: where the flight starts or ends at the planet, the moon and the station.
    // A launch site and a moon stand to each other as recorded about once a day (MoonTurn), and the station is
    // then anywhere on its orbit. So the time at the moon alone is timed: the path there is turned to where the
    // moon is then (MoonTurn, any time is one), and the station passes the meeting point as it would on a flight
    // over a planet that turns as slowly as the moon goes round (StationOverhead), once per lap of the station.
    // What the way out and the way home have to change for the planet's end to fit follows from it (MoonWay).
    //
    // A flight from the ground that docks round the planet first leaves on a pass of that station over the launch
    // site (StationOverhead): the whole climb is flown over the ground, and the wait after the dock does the rest.
    //
    // A flight that leaves nothing at the planet changes nothing: it leaves when it has to arrive.
    // Nothing here names a body or knows a route. Pure.
    internal sealed class MoonMeeting : LowOrbitMeeting
    {
        // A launch is moved until the station stands at the meeting point to this many seconds.
        private const double SettledSeconds = 1e-5;
        private const int SettleSteps = 20;
        // The passes of about a year at the slowest useful station are asked for one that can be flown.
        private const int StepsProbed = 4096;
        private const int StepsWanted = 64;

        /// <summary>One launch, which changes something on each of its two ways.</summary>
        internal sealed class MetLaunch : Launch
        {
            public readonly MoonWay.FlownWay Out, Home;
            /// <summary>What its ships are aimed by.</summary>
            public readonly MoonLaunch Aim;
            internal override double NextLeftoverSeconds { get; }

            internal MetLaunch(
                MoonMeeting meeting, double arrivesAfterSeconds, in MoonWay.FlownWay way, in MoonWay.FlownWay home,
                double leftoverSeconds, PathChange[] changes)
                : base(arrivesAfterSeconds - way.Seconds, arrivesAfterSeconds, way.Wait,
                    meeting.DocksAt == MoonDock.WayHome ? meeting.homeWay.LateAtStation(arrivesAfterSeconds, home)
                        : meeting.DocksAt == MoonDock.WayOut ? meeting.OutWay.LateAtStation(arrivesAfterSeconds, way) : leftoverSeconds, changes,
                    new LoopPathLaunch(arrivesAfterSeconds - way.Seconds, meeting.atTheMoonUT, changes, meeting.BodyAt))
            {
                NextLeftoverSeconds = meeting.nextDocksAt == MoonDock.WayHome ? meeting.homeWay.LateAtStation(arrivesAfterSeconds, home) : leftoverSeconds;
                Out = way;
                Home = home;
                Aim = new MoonLaunch(arrivesAfterSeconds, way.Way, home.Way);
            }

            internal override bool LeavesStagesOut => Out.Changes;

            internal override LadderCircling WaitAt(double ut)
                => Home.Wait != null && Home.Wait.AtUT == ut ? Home.Wait : base.WaitAt(ut);

            internal override string Words() => Home.Wait != null ? $"home=[{Home.Wait}] " : "";

            internal override LadderWait[] ToWaits()
            {
                List<LadderWait> waits = null;
                foreach (PathChange c in Changes)
                    if (Out.Wait == null || c.AtUT != Out.Wait.AtUT)
                        (waits = waits ?? new List<LadderWait>()).Add(new LadderWait
                        {
                            Kind = Home.Wait != null && c.AtUT == Home.Wait.AtUT ? WaitKind.LowOrbit : WaitKind.CoastStretch,
                            AtUT = c.AtUT, Steps = 1, StepSeconds = c.Seconds,
                        });
                return waits?.ToArray();
            }
        }

        private readonly MoonTurn moon;
        // What the flight meets at the moon: its station, else the moon itself.
        private readonly ITurnedLaunchGrid met;
        // Null for a flight that touches nothing of the planet on that way.
        /// <summary>The way out; null for a flight that does not start at the planet.</summary>
        internal readonly MoonWay OutWay;
        private readonly MoonWay homeWay;
        private readonly MoonTrip trip;
        // A recorded instant between the two ways.
        private readonly double atTheMoonUT;

        internal MoonTurn Moon => moon;

        /// <summary>Where the station is that it docks with first.</summary>
        internal MoonDock DocksAt { get; private set; }
        // The same for the station it goes on to.
        private MoonDock nextDocksAt;

        /// <summary>False for a flight that meets no station there.</summary>
        internal bool MeetsAtTheMoon => met is StationOverhead;

        internal override string Name => "moon meeting";

        /// <summary>The share of the station's passes a launch can be taken on, of those asked (0 to 1).</summary>
        internal double UsableShare { get; private set; }

        private MoonMeeting(
            MoonTurn moon, ITurnedLaunchGrid met, in MoonTrip trip, MoonWay outWay, MoonWay homeWay, LowOrbitCompanions companions)
            : base(outWay?.LowOrbit, companions)
        {
            this.moon = moon;
            this.met = met;
            PeriodSeconds = met.PeriodSeconds;
            BiasSeconds = met.BiasSeconds;
            this.trip = trip;
            OutWay = outWay;
            this.homeWay = homeWay;
            atTheMoonUT = trip.CrossingUTs[0];
            PathTurn = outWay == null && homeWay == null ? moon.PathTurn
                : moon.PathTurn.Between(outWay?.TurnsAtUT ?? double.NaN, outWay?.Tie.PathTurnAt(trip.PlanetName),
                    homeWay?.TurnsAtUT ?? double.NaN, homeWay?.Tie.PathTurnAt(trip.PlanetName));
        }

        /// <summary>
        /// The launches that meet <paramref name="station"/> with the path of <paramref name="trip"/> turned to
        /// <paramref name="moon"/>, whose launches must be any time then; null for a flight that meets none there, and for one to several moons, whose own steps hold their stations. <paramref name="outWay"/> and
        /// <paramref name="homeWay"/> are null for a way on which the flight touches nothing of the planet.
        /// Null with <paramref name="reason"/> when no pass within reach can be flown. Pure.
        /// </summary>
        internal static MoonMeeting TryBuild(
            MoonTurn moon, StationOverhead station, in MoonTrip trip, MoonWay outWay, MoonWay homeWay, out string reason,
            LowOrbitCompanions companions = null, MoonDock docksAt = MoonDock.AtTheMoon, MoonDock nextDocksAt = MoonDock.AtTheMoon)
        {
            reason = null;
            if (moon == null || (station != null && !moon.AnyTime))
            {
                reason = "the flight cannot follow its moon at any time";
                return null;
            }
            var meeting = new MoonMeeting(moon, station ?? (ITurnedLaunchGrid)moon, trip, outWay, homeWay, companions)
            {
                DocksAt = docksAt, nextDocksAt = nextDocksAt,
            };
            int good = 0, asked = 0;
            long probed = moon.StepsPerSearch ?? StepsProbed;
            while (asked < probed && (asked < StepsWanted || good == 0))
                if (meeting.TryReadLaunch(asked++, out _))
                    good++;
            meeting.UsableShare = good / (double)asked;
            if (good > 0)
                return meeting;
            reason = $"no launch can be flown [{meeting}]";
            return null;
        }

        private string BodyAt(double ut) => trip.BodyAt(ut);

        // Up to a station on the way out the path is turned with the ground. From then on it goes round with the moon,
        // and so does what is flown round that.
        internal override double TurnedSecondsAtStation(Launch launch)
            => DocksAt == MoonDock.WayOut ? launch.LeavesAfterSeconds
                : !MeetsAtTheMoon || DocksAt == MoonDock.WayHome ? double.NaN
                : moon.TurnRadians(launch.ArrivesAfterSeconds) / (2.0 * Math.PI) * moon.MoonDaySeconds;

        internal override double LastWaitBefore(double ut)
            => homeWay?.LowOrbit != null && homeWay.LowOrbit.LeaveUT < ut ? homeWay.LowOrbit.LeaveUT : base.LastWaitBefore(ut);

        private MetLaunch Make(double arrives, in MoonWay.FlownWay way, in MoonWay.FlownWay home, double leftover)
        {
            var changes = new List<PathChange>();
            OutWay?.AddChanges(way, changes);
            homeWay?.AddChanges(home, changes);
            return new MetLaunch(this, arrives, way, home, leftover, changes.ToArray());
        }

        /// <summary>The launch that meets the station on pass <paramref name="step"/>; false when it passes too far
        /// off, the moon is out of reach or one of the two ways cannot be flown. Pure.</summary>
        internal override bool TryReadLaunch(long step, out Launch launch)
        {
            launch = null;
            double arrives = step * PeriodSeconds - BiasSeconds;
            double leftover = double.NaN, catchUp = (met as StationOverhead)?.CatchUp ?? 1.0;
            for (int i = 0; i < SettleSteps; i++)
            {
                leftover = met.LeftoverOrNaN(arrives);
                if (double.IsNaN(leftover))
                    return false;
                if (Math.Abs(leftover) <= SettledSeconds)
                    break;
                arrives -= leftover * catchUp;
            }
            return Math.Abs(leftover) <= SettledSeconds && TryFly(arrives, leftover, out launch);
        }

        private bool TryFly(double arrives, double leftover, out Launch launch)
        {
            launch = null;
            MoonWay.FlownWay way = default, home = default;
            if ((OutWay != null && !OutWay.TryFly(arrives, out way)) || (homeWay != null && !homeWay.TryFly(arrives, out home)))
                return false;
            MetLaunch found = Make(arrives, way, home, leftover);
            if (moon.Bends != null ? !moon.TryAim(found.Aim, out _) : double.IsNaN(moon.LeftoverOrNaN(arrives)))
                return false;
            launch = found;
            return true;
        }

        internal override Launch Restore(
            double leavesAfterSeconds, LadderCircling circling, IReadOnlyList<LadderWait> later, out string problem)
        {
            problem = null;
            double outWait = circling?.Seconds ?? 0.0, outExtra = 0.0, homeExtra = 0.0, homeWait = 0.0;
            for (int i = 0; i < (later?.Count ?? 0); i++)
            {
                double seconds = later[i].Steps * later[i].StepSeconds;
                if (later[i].Kind == WaitKind.LowOrbit && homeWay != null && homeWay.WaitsAt(later[i].AtUT))
                    homeWait = seconds;
                else if (later[i].Kind == WaitKind.CoastStretch && OutWay != null && OutWay.StretchesAt(later[i].AtUT))
                    outExtra = seconds;
                else if (later[i].Kind == WaitKind.CoastStretch && homeWay != null && homeWay.StretchesAt(later[i].AtUT))
                    homeExtra = seconds;
                else
                {
                    problem = later[i] + ": " + StationLadder.WaitPlaceGone;
                    return null;
                }
            }
            double arrives = leavesAfterSeconds + outWait + outExtra;
            MoonWay.FlownWay way = default, home = default;
            if (OutWay != null ? !OutWay.TryRestore(arrives, outWait, outExtra, out way) : outWait != 0.0)
                problem = "the low orbit is gone";
            else if (homeWay != null && !homeWay.TryRestore(arrives, homeWait, homeExtra, out home))
                problem = "the low orbit on the way home is gone";
            return problem == null ? Make(arrives, way, home, met.LeftoverOrNaN(arrives)) : null;
        }

        /// <summary>How the station passes an arrival <paramref name="offsetSeconds"/> after the recorded one.</summary>
        public override bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
            => met.TryReadPass(offsetSeconds, out leftoverSeconds, out missMeters);

        public override double LeftoverOrNaN(double offsetSeconds)
        {
            double leftover = met.LeftoverOrNaN(offsetSeconds);
            return !double.IsNaN(leftover) && TryFly(offsetSeconds, leftover, out _) ? leftover : double.NaN;
        }

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return (MeetsAtTheMoon ? "station=[" + met + "] " : "") + "moon=[" + moon + "] out=[" + (OutWay?.ToString() ?? "as recorded") + "] home=["
                + (homeWay?.ToString() ?? "as recorded") + "] beside=[" + Companions + "] flown=" + UsableShare.ToString("F3", ic);
        }
    }
}
