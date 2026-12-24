using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight between a planet and a station round one of its own moons (rules file section 6,
    // plan-route-catch-up-hop.md section 11).
    //
    // A flight that meets no station at the moon is timed by the moon alone (MoonTurn's own steps), and its planet's
    // end by the station there.
    //
    // Three things have to fit at once: where the flight starts or ends at the planet, the moon and the station.
    // A launch site and a moon stand to each other as recorded about once a day (MoonTurn), and the station is
    // then anywhere on its orbit. So the time at the moon alone is timed: the path there is turned to where the
    // moon is then (MoonTurn, any time is one), and the station passes the meeting point as it would on a flight
    // over a planet that turns as slowly as the moon goes round (StationOverhead), once per lap of the station.
    // What the way out and the way home have to change for the planet's end to fit follows from it (MoonWay).
    //
    // A flight that leaves nothing at the planet changes nothing: it leaves when it has to arrive.
    // Nothing here names a body or knows a route. Pure.
    internal sealed class MoonMeeting : ITurnedLaunchGrid
    {
        // A launch is moved until the station stands at the meeting point to this many seconds.
        private const double SettledSeconds = 1e-5;
        private const int SettleSteps = 8;
        // The passes of about a year at the slowest useful station are asked for one that can be flown.
        private const int StepsProbed = 4096;
        private const int StepsWanted = 64;

        /// <summary>One launch: when it leaves, what it changes on its two ways, and what is left. Immutable.</summary>
        internal sealed class MetLaunch
        {
            /// <summary>The launch's delay after the recorded one, and its delay at the moon.</summary>
            public readonly double LeavesAfterSeconds;
            public readonly double ArrivesAfterSeconds;
            public readonly MoonWay.FlownWay Out, Home;
            /// <summary>What its ships are aimed by.</summary>
            public readonly MoonLaunch Aim;
            /// <summary>How late it is at the station it docks with, else at the moon.</summary>
            public readonly double LeftoverSeconds;
            /// <summary>What it adds and leaves out, in the order it is flown.</summary>
            public readonly PathChange[] Changes;
            internal readonly LoopPathLaunch Path;

            internal MetLaunch(
                MoonMeeting meeting, double arrivesAfterSeconds, in MoonWay.FlownWay way, in MoonWay.FlownWay home, double leftoverSeconds)
            {
                Out = way;
                Home = home;
                ArrivesAfterSeconds = arrivesAfterSeconds;
                LeavesAfterSeconds = arrivesAfterSeconds - way.Seconds;
                Aim = new MoonLaunch(arrivesAfterSeconds, way.Way, home.Way);
                LeftoverSeconds = meeting.DocksAtHome ? meeting.homeWay.LateAtStation(arrivesAfterSeconds, home) : leftoverSeconds;
                var changes = new List<PathChange>();
                meeting.OutWay?.AddChanges(way, changes);
                meeting.homeWay?.AddChanges(home, changes);
                Changes = changes.ToArray();
                Path = new LoopPathLaunch(LeavesAfterSeconds, meeting.atTheMoonUT, Changes, meeting.BodyAt);
            }

            /// <summary>The seconds it runs longer than recorded.</summary>
            internal double ExtraSeconds => Out.Seconds + Home.Seconds;

            /// <summary>What it changes besides the wait in the low orbit it leaves for the moon, as it is saved;
            /// null for nothing.</summary>
            internal LadderWait[] ToWaits()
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

        public double PeriodSeconds => met.PeriodSeconds;
        public double BiasSeconds => met.BiasSeconds;
        public LoopPathTurn PathTurn { get; }

        internal MoonTurn Moon => moon;

        /// <summary>The station it docks with is the one its way home ends at.</summary>
        internal bool DocksAtHome { get; private set; }

        /// <summary>False for a flight that meets no station there.</summary>
        internal bool MeetsAtTheMoon => met is StationOverhead;

        /// <summary>What flies beside the ship while it waits.</summary>
        internal LowOrbitCompanions Companions { get; private set; }

        /// <summary>The station the flight starts at, as the launches were timed to it; null with none.</summary>
        internal PhaseConstraint? StartStation { get; set; }

        /// <summary>The share of the station's passes a launch can be taken on, of those asked (0 to 1).</summary>
        internal double UsableShare { get; private set; }

        private MoonMeeting(MoonTurn moon, ITurnedLaunchGrid met, in MoonTrip trip, MoonWay outWay, MoonWay homeWay)
        {
            this.moon = moon;
            this.met = met;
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
        /// <paramref name="moon"/>, whose launches must be any time then; null for a flight that meets none there. <paramref name="outWay"/> and
        /// <paramref name="homeWay"/> are null for a way on which the flight touches nothing of the planet.
        /// Null with <paramref name="reason"/> when no pass within reach can be flown. Pure.
        /// </summary>
        internal static MoonMeeting TryBuild(
            MoonTurn moon, StationOverhead station, in MoonTrip trip, MoonWay outWay, MoonWay homeWay, out string reason,
            LowOrbitCompanions companions = null, bool docksAtHome = false)
        {
            reason = null;
            if (moon == null || (station != null && !moon.AnyTime))
            {
                reason = "the flight cannot follow its moon at any time";
                return null;
            }
            var meeting = new MoonMeeting(moon, station ?? (ITurnedLaunchGrid)moon, trip, outWay, homeWay)
            {
                Companions = companions ?? LowOrbitCompanions.None,
                DocksAtHome = docksAtHome,
            };
            int good = 0, asked = 0;
            while (asked < StepsProbed && (asked < StepsWanted || good == 0))
                if (meeting.TryReadLaunch(asked++, out _))
                    good++;
            meeting.UsableShare = good / (double)asked;
            if (good > 0)
                return meeting;
            reason = $"no launch can be flown [{meeting}]";
            return null;
        }

        private string BodyAt(double ut) => trip.BodyAt(ut);

        /// <summary>The launch that meets the station on pass <paramref name="step"/>; false when it passes too far
        /// off, the moon is out of reach or one of the two ways cannot be flown. Pure.</summary>
        internal bool TryReadLaunch(long step, out MetLaunch launch)
        {
            launch = null;
            double arrives = step * PeriodSeconds - BiasSeconds;
            double leftover = double.NaN;
            for (int i = 0; i < SettleSteps; i++)
            {
                leftover = met.LeftoverOrNaN(arrives);
                if (double.IsNaN(leftover))
                    return false;
                if (Math.Abs(leftover) <= SettledSeconds)
                    break;
                arrives -= leftover;
            }
            return Math.Abs(leftover) <= SettledSeconds && TryFly(arrives, leftover, out launch);
        }

        private bool TryFly(double arrives, double leftover, out MetLaunch launch)
        {
            launch = null;
            MoonWay.FlownWay way = default, home = default;
            if ((OutWay != null && !OutWay.TryFly(arrives, out way)) || (homeWay != null && !homeWay.TryFly(arrives, out home)))
                return false;
            var found = new MetLaunch(this, arrives, way, home, leftover);
            if (moon.Bends != null ? !moon.TryAim(found.Aim, out _) : double.IsNaN(moon.LeftoverOrNaN(arrives)))
                return false;
            launch = found;
            return true;
        }

        /// <summary>
        /// A launch as it was saved: it left <paramref name="leavesAfterSeconds"/> after the recorded one, waited
        /// <paramref name="circling"/> in the low orbit and changed <paramref name="later"/> besides. Null with
        /// <paramref name="problem"/> when this recording has no place for one of them any more. Pure.
        /// </summary>
        internal MetLaunch Restore(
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
            return problem == null ? new MetLaunch(this, arrives, way, home, met.LeftoverOrNaN(arrives)) : null;
        }

        /// <summary>How the station passes an arrival <paramref name="offsetSeconds"/> after the recorded one.</summary>
        public bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
            => met.TryReadPass(offsetSeconds, out leftoverSeconds, out missMeters);

        public double LeftoverOrNaN(double offsetSeconds)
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
