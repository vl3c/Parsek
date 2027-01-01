using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>Where a flight between a planet and its moon docks: with the station round the moon, or with one round the
    /// planet on the way out or after the way home. Where it meets two of the planet's on one way, the one farther from the
    /// moon is the first or the last.</summary>
    internal enum MoonDock { AtTheMoon, WayOut, WayHome, FirstOnTheWayOut, LastOnTheWayHome }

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
    // A flight that goes down from the moon's station to a ground there that turns against the planet, and then on,
    // waits twice (GroundVisit): before the way down until that ground fits, and after it until the moon does.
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

        /// <summary>The part of a visit to the moon that is turned with its ground, where that turns by itself: from
        /// the wait before the way down to the one after the way up.</summary>
        internal sealed class GroundVisit
        {
            /// <summary>The wait for the ground; null for a flight that starts at the station: it leaves when that passes
            /// over the recorded ground.</summary>
            public MoonWay Down;
            /// <summary>The wait for the moon. Null for a flight that ends there, and for one that flew no level orbit
            /// after it: the way home then bends at the edge of the moon's space.</summary>
            public MoonWay Up;
            /// <summary>A recorded instant of it.</summary>
            public double AtUT;
            /// <summary>The wait before the way down is flown in the station's own orbit, which finds the ship beside it
            /// at each later dock.</summary>
            public bool WaitsBesideStation;
        }

        /// <summary>One launch, which changes something on each of its two ways.</summary>
        internal sealed class MetLaunch : Launch
        {
            public readonly MoonWay.FlownWay Out, Home, Down, Up;
            internal override MoonLaunch? OfTheMoon { get; }
            private readonly MoonMeeting meeting;
            private readonly double leftoverAtTheMoon;

            internal MetLaunch(
                MoonMeeting meeting, double arrivesAfterSeconds, in MoonWay.FlownWay way, in MoonWay.FlownWay down, in MoonWay.FlownWay up,
                in MoonWay.FlownWay home, double leftoverSeconds, PathChange[] changes)
                : base(arrivesAfterSeconds - way.Seconds, arrivesAfterSeconds, way.Beside ?? way.Wait,
                    meeting.LateAt(meeting.DocksAt, arrivesAfterSeconds, arrivesAfterSeconds + down.Seconds + up.Seconds, way, home, leftoverSeconds), changes,
                    new LoopPathLaunch(arrivesAfterSeconds - way.Seconds, meeting.atTheMoonUT, changes, meeting.BodyAt,
                        comesBackUT: meeting.ground != null ? meeting.trip.HomeUT : double.NaN, onTheGroundUT: meeting.ground?.AtUT ?? double.NaN,
                        fromTheFirstStationUT: meeting.OutWay?.Tie.Hop?.OnTheWayUT ?? double.NaN,
                        turnedFurther: meeting.TurnedFurther(arrivesAfterSeconds, arrivesAfterSeconds + down.Seconds + up.Seconds, way, home)))
            {
                double waits = down.Seconds + up.Seconds;
                this.meeting = meeting;
                leftoverAtTheMoon = leftoverSeconds;
                Out = way;
                Home = home;
                Down = down;
                Up = up;
                OfTheMoon = new MoonLaunch(arrivesAfterSeconds + waits, way.Way, home.Way, -waits);
            }

            internal override double LeftoverAtLaterDock(int laterDock)
                => meeting.LateAt(DockAt(laterDock), ArrivesAfterSeconds,
                    ArrivesAfterSeconds + Down.Seconds + Up.Seconds, Out, Home, leftoverAtTheMoon);

            private MoonDock DockAt(int laterDock)
                => laterDock <= meeting.laterDocks.Length ? meeting.laterDocks[laterDock - 1] : MoonDock.AtTheMoon;

            // After whole laps alone the second station on the way home is off by up to its own limit, and the last coast is aimed at it.
            // So is the second on the way out, where the ship waits there.
            internal override bool MeetsLaterDock(int laterDock, double leftoverSeconds, double toleranceSeconds)
                => DockAt(laterDock) == MoonDock.WayOut && meeting.OutWay?.Tie.Hop?.AtTheSecond != null
                    ? meeting.OutWay.Tie.Hop.Passes.IsInTime(leftoverSeconds)
                    : DockAt(laterDock) == MoonDock.LastOnTheWayHome && meeting.homeWay?.Tie.Hop?.InWholeLaps == true
                    ? meeting.homeWay.Tie.Hop.Passes.IsInTime(leftoverSeconds)
                    : base.MeetsLaterDock(laterDock, leftoverSeconds, toleranceSeconds);

            internal override bool LeavesStagesOut => Out.Changes || Home.Changes || Down.Changes || Up.Changes;

            internal override LadderCircling WaitAt(double ut)
                => Array.Find(new[] { Out.Wait, Down.Wait, Up.Wait, Home.Wait, Home.Beside }, w => w != null && w.AtUT == ut) ?? base.WaitAt(ut);

            internal override string Words()
                => (Out.Beside != null && Out.Wait != null ? $"before the way out=[{Out.Wait}] " : "") + (Down.Wait != null ? $"before the way down=[{Down.Wait}] " : "") + (Up.Wait != null ? $"after the way up=[{Up.Wait}] " : "")
                    + (Home.Wait != null ? $"home=[{Home.Wait}] " : "") + (Home.Beside != null ? $"docked at home=[{Home.Beside}] " : "");

            internal override LadderWait[] ToWaits()
            {
                List<LadderWait> waits = null;
                foreach (PathChange c in Changes)
                    if (Wait == null || c.AtUT != Wait.AtUT)
                    {
                        LadderCircling circles = WaitAt(c.AtUT);
                        long laps = circles?.Laps ?? 1;
                        (waits = waits ?? new List<LadderWait>()).Add(new LadderWait
                        {
                            Kind = circles != null ? WaitKind.LowOrbit : WaitKind.CoastStretch, AtUT = c.AtUT, Steps = laps, StepSeconds = c.Seconds / laps,
                        });
                    }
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
        private readonly GroundVisit ground;
        // A recorded instant between the two ways.
        private readonly double atTheMoonUT;

        internal override MoonTurn Moon => moon;

        /// <summary>Between the grounds of the planet and the moon alone nothing is timed after <see cref="LastTimedUT"/>.</summary>
        internal override bool LetsDockedTimeOut => MeetsGroundsAlone;

        /// <summary>The flight meets no station, but the grounds of both bodies.</summary>
        internal bool MeetsGroundsAlone { get; set; }

        /// <summary>The recorded instant after which nothing of it is timed: the last crossing, change of its path and wait. From there on
        /// it follows the ground it lands on.</summary>
        internal double LastTimedUT
        {
            get
            {
                double last = Math.Max(trip.LastCrossingUT, moon.Bends?.LastEndUT ?? double.NegativeInfinity);
                foreach (MoonWay way in new[] { OutWay, homeWay })
                    if (way != null)
                        last = Math.Max(last, Math.Max(way.LowOrbit?.LeaveUT ?? double.NegativeInfinity,
                            double.IsNaN(way.TurnsAtUT) ? double.NegativeInfinity : way.TurnsAtUT));
                return last;
            }
        }

        /// <summary>Where the station is that it docks with first.</summary>
        internal MoonDock DocksAt { get; private set; }
        // The same for the stations it goes on to, in order.
        private MoonDock[] laterDocks;

        /// <summary>How many docks after the first its launches are timed to.</summary>
        internal int LaterDocks => laterDocks.Length;

        private bool meetsTwoOnTheWayOut;

        /// <summary>False for a flight that meets no station there.</summary>
        internal bool MeetsAtTheMoon => met is StationOverhead;

        internal override string Name => "moon meeting";

        /// <summary>The share of the station's passes a launch can be taken on, of those asked (0 to 1).</summary>
        internal double UsableShare { get; private set; }

        private MoonMeeting(
            MoonTurn moon, ITurnedLaunchGrid met, in MoonTrip trip, MoonWay outWay, MoonWay homeWay, LowOrbitCompanions companions,
            GroundVisit ground)
            : base(outWay?.Tie.Hop?.Beside ?? outWay?.Tie.Hop?.AtTheSecond?.Docked ?? outWay?.LowOrbit, companions)
        {
            this.moon = moon;
            this.met = met;
            PeriodSeconds = met.PeriodSeconds;
            BiasSeconds = met.BiasSeconds;
            this.trip = trip;
            OutWay = outWay;
            this.homeWay = homeWay;
            atTheMoonUT = trip.CrossingUTs[0];
            this.ground = ground;
            PathTurn = ground != null ? TurnOverAVisit() : outWay == null && homeWay == null ? moon.PathTurn
                : moon.PathTurn.Between(outWay?.TurnsAtUT ?? double.NaN, outWay?.Tie.PathTurnAt(trip.PlanetName),
                    homeWay?.TurnsAtUT ?? double.NaN, homeWay?.PathTurnAt(trip.PlanetName));
        }

        // With the ground of the moon between its two waits, and around that as any other flight.
        private LoopPathTurn TurnOverAVisit()
        {
            double homeUT = homeWay?.TurnsAtUT ?? double.NaN;
            LoopPathTurn home = homeWay?.Tie.PathTurnAt(trip.PlanetName);
            LoopPathTurn there = ground.Up == null ? moon.PathTurnOverTheGround.Between(double.NaN, null, homeUT, home)
                : moon.PathTurnOverTheGround.Between(double.NaN, null, ground.Up.TurnsAtUT, moon.PathTurn.Between(double.NaN, null, homeUT, home));
            return ground.Down == null ? there
                : moon.PathTurn.Between(OutWay?.TurnsAtUT ?? double.NaN, OutWay?.Tie.PathTurnAt(trip.PlanetName), ground.Down.TurnsAtUT, there);
        }

        /// <summary>
        /// The launches that meet <paramref name="station"/> with the path of <paramref name="trip"/> turned to
        /// <paramref name="moon"/>, whose launches must be any time then; null for a flight that meets none there, and for one to several moons, whose own steps hold their stations. <paramref name="outWay"/> and
        /// <paramref name="homeWay"/> are null for a way on which the flight touches nothing of the planet.
        /// Null with <paramref name="reason"/> when no pass within reach can be flown. Pure.
        /// </summary>
        internal static MoonMeeting TryBuild(
            MoonTurn moon, StationOverhead station, in MoonTrip trip, MoonWay outWay, MoonWay homeWay, out string reason,
            LowOrbitCompanions companions = null, MoonDock docksAt = MoonDock.AtTheMoon, MoonDock[] laterDocks = null,
            GroundVisit ground = null)
        {
            reason = null;
            if (moon == null || (station != null && !moon.AnyTime))
            {
                reason = "the flight cannot follow its moon at any time";
                return null;
            }
            var meeting = new MoonMeeting(moon, station ?? (ITurnedLaunchGrid)moon, trip, outWay, homeWay, companions, ground)
            {
                DocksAt = docksAt, laterDocks = laterDocks ?? new MoonDock[0], meetsTwoOnTheWayOut = docksAt == MoonDock.FirstOnTheWayOut,
            };
            // The first step is the recorded flight itself, which can always be flown: it says nothing about any launch after it.
            int good = 0, asked = 0;
            long probed = moon.StepsPerSearch ?? StepsProbed;
            while (asked < probed && (asked < StepsWanted || good == 0))
                if (meeting.TryReadLaunch(++asked, out _))
                    good++;
            meeting.UsableShare = good / (double)asked;
            if (good > 0)
                return meeting;
            reason = $"no launch can be flown [{meeting}]";
            return null;
        }

        /// <summary>The share of the passes in one lap of the moon a launch can be taken on, read at even steps (0 to 1).
        /// Pure.</summary>
        internal double ShareOverALap()
        {
            const int Asked = 72;
            double stride = Math.Max(1.0, Math.Abs(moon.MeanLapSeconds) / PeriodSeconds / Asked);
            int good = 0;
            for (int i = 1; i <= Asked; i++)
                if (TryReadLaunch((long)Math.Round(i * stride), out _))
                    good++;
            return good / (double)Asked;
        }

        // How late a launch that is at the moon and leaves it so much later than recorded is at that dock.
        private double LateAt(MoonDock dock, double arrives, double leaves, in MoonWay.FlownWay way, in MoonWay.FlownWay home, double atTheMoon)
        {
            // One of two that cannot be met as it stands to the other is not timed.
            bool hopsOut = OutWay?.Tie.Hop != null, hopsHome = homeWay?.Tie.Hop != null;
            switch (dock)
            {
                case MoonDock.FirstOnTheWayOut: return hopsOut ? OutWay.LateAtOtherStation(arrives, way) : OutWay.LateAtStation(arrives, way);
                case MoonDock.WayOut: return meetsTwoOnTheWayOut && !hopsOut ? double.NaN : OutWay.LateAtStation(arrives, way);
                case MoonDock.WayHome: return homeWay.LateAtStation(leaves, home);
                case MoonDock.LastOnTheWayHome: return hopsHome ? homeWay.LateAtOtherStation(leaves, home) : double.NaN;
                default: return atTheMoon;
            }
        }

        // The way between two stations of the planet, where the first was moved after this launch had left it: null for neither.
        private PathChange[] TurnedFurther(double arrives, double leaves, in MoonWay.FlownWay way, in MoonWay.FlownWay home)
        {
            if (way.MovedSeconds == 0.0 && home.MovedSeconds == 0.0)
                return null;
            var parts = new List<PathChange>();
            void Add(StationHop hop, double offset, double moved)
            {
                if (hop != null)
                    parts.Add(new PathChange { AtUT = hop.OnTheWayUT, Seconds = hop.TurnedFurtherSeconds(offset, moved) });
            }
            Add(OutWay?.Tie.Hop, arrives - way.ToStationSeconds, way.MovedSeconds);
            Add(homeWay?.Tie.Hop, leaves + home.Seconds, home.MovedSeconds);
            return parts.ToArray();
        }

        private string BodyAt(double ut) => trip.BodyAt(ut);

        internal bool IsAtTheMoon(double ut) => trip.BodyAt(ut) == trip.MoonName;

        // Up to a station on the way out the path is turned with the ground, or with the station it starts at. From then on it goes round with the moon,
        // and so does what is flown round that.
        internal override double TurnedSecondsAtStation(Launch launch)
            => OutWay?.Tie.Hop?.AtTheSecond != null && DocksAt == MoonDock.WayOut ? 0.0
                : DocksAt == MoonDock.WayOut || DocksAt == MoonDock.FirstOnTheWayOut
                    ? OutWay.Tie.Hop?.Beside != null || OutWay.Tie.Hop == null ? launch.LeavesAfterSeconds
                        : OutWay.Tie.PathTurnAt(trip.PlanetName).SecondsAt(trip.PlanetName, launch.LeavesAfterSeconds)
                            + OutWay.Tie.Hop.TurnedFurtherSeconds(launch.LeavesAfterSeconds, (launch as MetLaunch)?.Out.MovedSeconds ?? 0.0)
                : DocksAt == MoonDock.WayHome && homeWay.Tie.Moon != null
                    ? homeWay.Tie.TurnedSeconds(launch.ArrivesAfterSeconds + ((MetLaunch)launch).Home.Seconds)
                : !MeetsAtTheMoon || DocksAt == MoonDock.WayHome ? double.NaN
                : ground != null && ground.Down == null ? launch.ArrivesAfterSeconds
                : moon.TurnRadians(launch.ArrivesAfterSeconds) / (2.0 * Math.PI) * moon.MoonDaySeconds;

        // The last one first.
        internal override IEnumerable<LowOrbitWait> LowOrbitWaits => new[]
        {
            homeWay?.Tie.Hop?.Beside, homeWay?.LowOrbit, ground?.Up?.LowOrbit, ground?.Down?.LowOrbit, OutWay?.LowOrbit, OutWay?.Tie.Hop?.AtTheSecond?.Docked, OutWay?.Tie.Hop?.Beside,
        };

        internal override double LastWaitBefore(double ut)
        {
            foreach (LowOrbitWait wait in LowOrbitWaits)
                if (wait != null && wait.LeaveUT < ut)
                    return wait.LeaveUT;
            return double.NegativeInfinity;
        }

        internal override bool WaitsBesideItsStation(double fromUT, double toUT)
            => ground != null && (ground.Down == null || ground.WaitsBesideStation) && !(ground.Up?.TurnsAtUT < toUT) && !(trip.HomeUT <= toUT);

        private MetLaunch Make(
            double arrives, in MoonWay.FlownWay way, in MoonWay.FlownWay down, in MoonWay.FlownWay up, in MoonWay.FlownWay home, double leftover)
        {
            var changes = new List<PathChange>();
            OutWay?.AddChanges(way, changes);
            ground?.Down?.AddChanges(down, changes);
            ground?.Up?.AddChanges(up, changes);
            homeWay?.AddChanges(home, changes);
            return new MetLaunch(this, arrives, way, down, up, home, leftover, changes.ToArray());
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
            MoonWay.FlownWay way = default, down = default, up = default, home = default;
            if ((OutWay != null && !OutWay.TryFly(arrives, out way)) || (ground?.Down != null && !ground.Down.TryFly(arrives, out down)))
                return false;
            double leaves = arrives + down.Seconds;
            if ((ground?.Up != null && !ground.Up.TryFlyFromStation(leaves, out leaves, out up)) || (homeWay != null && !homeWay.TryFly(leaves, out home)))
                return false;
            MetLaunch found = Make(arrives, way, down, up, home, leftover);
            if (moon.Bends != null ? !moon.TryAim(found.OfTheMoon.Value, out _) : double.IsNaN(moon.LeftoverOrNaN(arrives)))
                return false;
            launch = found;
            return true;
        }

        internal override Launch Restore(
            double leavesAfterSeconds, LadderCircling circling, IReadOnlyList<LadderWait> later, out string problem)
        {
            problem = null;
            double outWait = circling?.Seconds ?? 0.0, outExtra = 0.0, homeExtra = 0.0, homeWait = 0.0, downWait = 0.0, upWait = 0.0, outDocked = 0.0, homeDocked = 0.0;
            if (circling != null && OutWay?.WaitsDockedAt(circling.AtUT) == true)
            {
                outDocked = outWait;
                outWait = 0.0;
            }
            long homeLaps = 1, outLaps = circling?.Laps ?? 1;
            for (int i = 0; i < (later?.Count ?? 0); i++)
            {
                double seconds = later[i].Steps * later[i].StepSeconds;
                if (later[i].Kind == WaitKind.LowOrbit && homeWay != null && homeWay.WaitsAt(later[i].AtUT))
                    homeWait = seconds;
                else if (later[i].Kind == WaitKind.LowOrbit && homeWay?.WaitsDockedAt(later[i].AtUT) == true)
                {
                    homeDocked = seconds;
                    homeLaps = later[i].Steps;
                }
                else if (later[i].Kind == WaitKind.LowOrbit && outDocked > 0.0 && OutWay.WaitsAt(later[i].AtUT))
                {
                    outWait = seconds;
                    outLaps = later[i].Steps;
                }
                else if (later[i].Kind == WaitKind.LowOrbit && ground?.Down?.WaitsAt(later[i].AtUT) == true)
                    downWait = seconds;
                else if (later[i].Kind == WaitKind.LowOrbit && ground?.Up?.WaitsAt(later[i].AtUT) == true)
                    upWait = seconds;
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
            double arrives = leavesAfterSeconds + outDocked + outWait + outExtra, leaves = arrives + downWait + upWait;
            MoonWay.FlownWay way = default, down = default, up = default, home = default;
            if (OutWay != null ? !OutWay.TryRestore(arrives, outWait, outExtra, out way, outDocked, 1, outLaps) : outWait != 0.0)
                problem = "the low orbit is gone";
            else if ((downWait != 0.0 && !ground.Down.TryRestore(arrives, downWait, 0.0, out down)) || (upWait != 0.0 && !ground.Up.TryRestore(leaves, upWait, 0.0, out up)))
                problem = "a low orbit it waited in at the moon is gone";
            else if (homeWay != null && !homeWay.TryRestore(leaves, homeWait, homeExtra, out home, homeDocked, homeLaps))
                problem = "the low orbit on the way home is gone";
            return problem == null ? Make(arrives, way, down, up, home, met.LeftoverOrNaN(arrives)) : null;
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
            return (MeetsAtTheMoon ? "station=[" + met + "] " : "") + "moon=[" + moon + "] out=[" + (OutWay?.ToString() ?? "as recorded") + "] "
                + (ground == null ? "" : "down=[" + (ground.Down?.ToString() ?? "as recorded") + "] up=[" + (ground.Up?.ToString() ?? "as recorded") + "] ") + "home=["
                + (homeWay?.ToString() ?? "as recorded") + "] beside=[" + Companions + "] flown=" + UsableShare.ToString("F3", ic);
        }
    }
}
