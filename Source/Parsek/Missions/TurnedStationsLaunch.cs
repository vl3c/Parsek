using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launches of a loop from one station to another round the same body, and on from there
    // (docs/dev/route-and-loop-rules.md, sections 3 and 4; owner, 2026-12-23 19:15: wait until the two line up
    // as in the flight, then turn the flown path).
    //
    // The path from a station on is turned by the angle that station has gone round since the recording
    // (StationTurn), so the ship leaves the real one at any place of its orbit. It leaves when the next station
    // then stands where the turned path ends: once per beat of the two, not only when both are back
    // at their recorded places. Docked there it waits the same way for the one after it, for a part of a beat of those
    // two, and the path from there on is turned with that station. So is what it flies after the last one: from a tilted or
    // stretched orbit it leaves when that station takes it along, less than a lap later. Nothing is circled. Pure.
    //
    // A ship that was docked for longer than a lap leaves a part of that out (section 15; owner, 2026-12-23 19:16: one
    // lap, for every kind of wait) and is off with the first pass of the next station from then on. The path goes with the
    // station it leaves, so the ship leaves it at its true place after any time.
    //
    // A ship that comes down goes round its last orbit until the place its way down was flown to is
    // under it again (LandingWait), and flies that over the ground it was recorded over. One that goes up to a station again from
    // there stands on the ground until that one passes over it as it did (StationOverhead): the ground is then the "station" it
    // leaves (GroundTurn), as it is for a flight that begins there.
    internal sealed class TurnedStationsLaunch : LowOrbitMeeting
    {
        /// <summary>One way of the flight: from the station the ship leaves to the next one, or to nowhere after the
        /// last.</summary>
        internal struct Leg
        {
            /// <summary>How the path turns with the station it leaves.</summary>
            public StationTurn From;
            /// <summary>When the next station stands where the path so turned ends; null after the last one.</summary>
            public StationOverhead To;
            /// <summary>The recorded instant, docked at the station it leaves, at which the ship waits; not a number
            /// on the first leg, which begins with the launch, and on the last one of a ship that has no moment to wait
            /// at: its path keeps the turn it had, and it has to begin at the station so.</summary>
            public double WaitUT;
            /// <summary>The recorded stay that instant lies in. The instant itself hangs on the station's lap, which reads
            /// otherwise from frame to frame while the player is on it: a saved wait is found by the stay.</summary>
            public double StayFromUT, StayUntilUT;
            /// <summary>The most of the docked time from <see cref="WaitUT"/> on that a launch may leave out; 0 for none.</summary>
            public double MostCutSeconds;
            /// <summary><see cref="To"/> is no dock but the station the flight begins at, which has to pass over the ground it
            /// comes down to first.</summary>
            public bool BeginsThere;
            /// <summary>The wait in the last orbit before the ground the ship leaves on this way; null for a way from a
            /// station, and where the path was over that ground already.</summary>
            public LandingWait Down;
            /// <summary>The ship that comes down after it.</summary>
            public uint Lander;
            /// <summary>The recorded dock at the next station, and how that station is timed.</summary>
            public double DockUT;
            public PhaseConstraint Station;
        }

        // The passes of the next station tried after a docked ship could leave, the launches the share of usable ones is
        // read from, and the laps the line-ups of two stations are counted over.
        private const int PassesTried = 64;
        private const int StepsProbed = 512;
        private const int LapsCounted = 65536;
        // A station a hair before its place is not waited for a whole beat, and no ship waits for less than this.
        private const double SameInstantSeconds = 0.002;
        // How far from the turned place a station may stand as the ship leaves it, beyond a push of it: the nearest of these
        // whose launches come at least half as often as with the last one. Before them all come the passes at which each station
        // it flies to is on time by its mean lap.
        private static readonly double[] LeftWithinMeters = { 0.0, 5000.0, 15000.0, StationLeaveBlend.MaxGapAtLeaveMeters };
        private const double SeldomTimes = 2.0;

        private sealed class StationsLaunch : Launch
        {
            private readonly TurnedStationsLaunch grid;
            // How much later than recorded the ship comes to each station.
            private readonly double[] arrives;

            internal StationsLaunch(TurnedStationsLaunch grid, double leaves, double[] arrives, PathChange[] changes, double landingSeconds)
                : base(leaves, arrives[0], null, grid.LeftoverAt(grid.docks[0], arrives[0]), changes,
                    new LoopPathLaunch(leaves, grid.partUTs, changes, ut => grid.bodyName, grid.standsUTs))
            {
                this.grid = grid;
                this.arrives = arrives;
                LandingSeconds = landingSeconds;
            }

            internal override double LandingSeconds { get; }

            // The ground goes on by itself under a path that turns with a station.
            internal override bool LeavesStagesOut => true;

            internal override double LeftoverAtLaterDock(int laterDock)
                => laterDock < arrives.Length ? grid.LeftoverAt(grid.docks[laterDock], arrives[laterDock]) : double.NaN;

            internal override bool LeavesDockedTimeOut => ExtraSeconds < 0.0;

            // The wait before a landing follows from the others.
            internal override LadderWait[] ToWaits()
            {
                PathChange[] docked = Array.FindAll(Changes, c => !grid.WaitsForALandingAt(c.AtUT));
                return docked.Length == 0 ? null : Array.ConvertAll(docked, c => new LadderWait
                {
                    Kind = WaitKind.DockedLaps, AtUT = c.AtUT, Steps = 1, StepSeconds = c.Seconds,
                });
            }
        }

        private readonly Leg[] legs;
        // Those that end at a station: all but the last one of a ship that flies on, and those down to the ground.
        private readonly int[] docks;
        // The waits before the landings asked for so far, while the launches are searched; null after that.
        private Dictionary<(LandingWait, double), (bool, double)> landingsRead;
        // The passes of the station each way from the ground ends at, for one it stands there for; null else.
        private readonly StationNextPass[] fromTheGround;
        // A recorded instant on each part of the path: the docks, the last orbit before a landing, and the stay on the ground.
        private readonly double[] partUTs;
        // Where it waits on the ground.
        private readonly double[] standsUTs;
        private readonly string bodyName;
        private readonly double daySeconds;

        internal override string Name => "station to station";

        internal override bool MeetsAlways(int laterDock) => laterDock < docks.Length;

        /// <summary>True when a launch may stay docked at some station for less than recorded.</summary>
        internal bool LetsDockedStaysOut => Array.Exists(legs, l => l.MostCutSeconds > 0.0);

        /// <summary>The stations after the first one the ship docks with, in the order it does.</summary>
        internal IReadOnlyList<PhaseConstraint> LaterStations { get; }

        /// <summary>The share of the launches asked for that can be flown (0 to 1).</summary>
        internal double UsableShare { get; private set; }

        /// <summary>The time from launch to launch the player asked for; 0 for one ship after the other.</summary>
        private double AskedSpacingSeconds { get; set; }

        /// <summary>The mean time between two launches of one ship, back before it leaves again.</summary>
        internal double MeanGapSeconds { get; private set; }

        internal override LandingAfterLaps Landing { get; }

        private TurnedStationsLaunch(Leg[] legs, double daySeconds, LowOrbitCompanions companions, LandingAfterLaps landing)
            : base(null, companions)
        {
            Landing = landing?.Wait != null ? landing : null;
            this.legs = legs;
            this.daySeconds = daySeconds;
            bodyName = legs[0].From.BodyName;
            var ends = new List<int>();
            var parts = new List<double>();
            var stands = new List<double>();
            fromTheGround = new StationNextPass[legs.Length];
            for (int i = 0; i < legs.Length; i++)
            {
                if (legs[i].Down != null)
                    parts.Add(legs[i].Down.HoldUT);
                if (StandsBefore(i))
                {
                    parts.Add(legs[i].WaitUT);
                    stands.Add(legs[i].WaitUT);
                    fromTheGround[i] = new StationNextPass(legs[i].To);
                }
                if (legs[i].To == null || legs[i].BeginsThere)
                    continue;
                ends.Add(i);
                parts.Add(legs[i].DockUT);
            }
            docks = ends.ToArray();
            standsUTs = stands.ToArray();
            if (Landing != null)
                parts.Add(Landing.Wait.HoldUT);
            partUTs = parts.ToArray();
            PeriodSeconds = legs[0].To.PeriodSeconds;
            BiasSeconds = legs[0].To.BiasSeconds;
            var later = new List<PhaseConstraint>();
            for (int n = 1; n < docks.Length; n++)
                later.Add(legs[docks[n]].Station);
            LaterStations = later;
            LoopPathTurn turn = Landing != null ? LoopPathTurn.WithGround : null;
            double untilUT = Landing != null ? LandingAfterLaps.TurnsFromUTOf(Landing.Wait) : double.NaN;
            for (int i = legs.Length - 1; i >= 0; i--)
            {
                if (i > 0 && double.IsNaN(legs[i].WaitUT))
                    continue;
                LoopPathTurn own = PathTurnWith(legs[i].From);
                turn = turn == null ? own : own.Between(double.NaN, null, untilUT, turn);
                untilUT = legs[i].WaitUT;
                if (legs[i].Down == null)
                    continue;
                // Over the ground on both sides of the stay there, which each launch is turned for by itself.
                turn = LoopPathTurn.WithGround.Between(double.NaN, null, untilUT, turn);
                untilUT = LandingAfterLaps.TurnsFromUTOf(legs[i].Down);
            }
            PathTurn = turn;
        }

        private LoopPathTurn PathTurnWith(StationTurn station)
            => station is GroundTurn ? LoopPathTurn.WithGround : PathTurnWith(station, bodyName, daySeconds);

        /// <summary>The ways down to the ground between two stations: the wait before each, and the ship.</summary>
        internal IEnumerable<KeyValuePair<LandingWait, uint>> WaysDown
        {
            get
            {
                foreach (Leg leg in legs)
                    if (leg.Down != null)
                        yield return new KeyValuePair<LandingWait, uint>(leg.Down, leg.Lander);
            }
        }

        // Whether the ship stands on the ground before it flies that way.
        private bool StandsBefore(int leg) => leg > 0 && legs[leg].From is GroundTurn;

        private bool WaitsForALandingAt(double ut) => ut == Landing?.Wait.HoldUT || Array.Exists(legs, l => l.Down?.HoldUT == ut);

        /// <summary>The path that turns with <paramref name="station"/>; one that stays where it was recorded in space for null.
        /// Pure.</summary>
        internal static LoopPathTurn PathTurnWith(StationTurn station, string bodyName, double daySeconds)
            => new LoopPathTurn(null, null, new Dictionary<string, Func<double, double>>(StringComparer.Ordinal)
            {
                [bodyName] = offset => station?.ShareOfTheGround(offset, daySeconds) ?? 0.0,
            });

        /// <summary>
        /// When the station <paramref name="live"/> stands where a path that turns with <paramref name="from"/> meets
        /// it. The numbers are those of <see cref="StationOverhead.TryBuild"/>; the station the ship left takes the
        /// place of the ground. Pure.
        /// </summary>
        internal static StationOverhead PassesFrom(
            StationTurn from, in StationMeetingPoint meeting, in StationLiveOrbit live, in TrajectoryMath.BoundaryFrame.BodyRotation body,
            double biasSeconds, double toleranceSeconds, double leadSeconds, double lateLimitSeconds, out string reason)
        {
            TrajectoryMath.BoundaryFrame.BodyRotation station = body;
            station.Rotates = true;
            station.RotationPeriod = 2.0 * Math.PI / from.Rate;
            return StationOverhead.TryBuild(
                meeting, live, station, biasSeconds, toleranceSeconds, leadSeconds, out reason, lateLimitSeconds, from.Radians);
        }

        /// <summary>The launches of a flight over <paramref name="legs"/>, all round one body that turns once in
        /// <paramref name="daySeconds"/>, <paramref name="spacingSeconds"/> apart at least. Null with
        /// <paramref name="reason"/> when they come more rarely than <paramref name="mostGapSeconds"/>, as between
        /// stations on tilted or stretched orbits, which the turned path fits at a few places alone. How often they come is
        /// read with the docked time they leave out. With <paramref name="fartherOff"/>, for a flight that has no other timing, the
        /// ship may leave a station that stands farther from the turned place (<see cref="LeftWithinMeters"/>). Pure.</summary>
        internal static TurnedStationsLaunch TryBuild(
            Leg[] legs, double daySeconds, double spacingSeconds, double mostGapSeconds, LowOrbitCompanions companions, out string reason,
            double spanSeconds, double askedSpacingSeconds, LandingAfterLaps landing = null, bool fartherOff = false)
        {
            // Every read asks for the same ways down, and on a slowly turning body one looks through hundreds of laps.
            var landings = new Dictionary<(LandingWait, double), (bool, double)>();
            TurnedStationsLaunch Within(double meters, bool anyPass) => Read(
                Array.ConvertAll(legs, l =>
                {
                    l.From = l.From.LeftWithin(meters);
                    l.To = anyPass ? l.To?.MetAtAnyPass() : l.To;
                    return l;
                }), daySeconds, spacingSeconds, companions, spanSeconds, askedSpacingSeconds, landing, landings);

            TurnedStationsLaunch grid = fartherOff ? Within(LeftWithinMeters[LeftWithinMeters.Length - 1], true) : Within(0.0, false);
            for (int i = -1; fartherOff && i < LeftWithinMeters.Length - 1 && !double.IsInfinity(grid.MeanGapSeconds); i++)
            {
                TurnedStationsLaunch nearer = Within(LeftWithinMeters[Math.Max(0, i)], i >= 0);
                if (!(nearer.MeanGapSeconds <= SeldomTimes * grid.MeanGapSeconds))
                    continue;
                grid = nearer;
                break;
            }
            bool often = grid.MeanGapSeconds <= mostGapSeconds;
            reason = often ? null : "a turned path fits its stations more rarely than every "
                + mostGapSeconds.ToString("F0", CultureInfo.InvariantCulture) + $"s [{grid}]";
            return often ? grid : null;
        }

        private static TurnedStationsLaunch Read(
            Leg[] legs, double daySeconds, double spacingSeconds, LowOrbitCompanions companions, double spanSeconds, double askedSpacingSeconds,
            LandingAfterLaps landing, Dictionary<(LandingWait, double), (bool, double)> landings)
        {
            var grid = new TurnedStationsLaunch(legs, daySeconds, companions, landing) { AskedSpacingSeconds = askedSpacingSeconds, landingsRead = landings };
            // The launch at step 0 is the recorded one, which always fits and tells nothing.
            int good = 0, flown = 0;
            double back = double.NegativeInfinity;
            for (int k = 1; k <= StepsProbed; k++)
            {
                if (!grid.TryReadLaunch(k, out Launch launch))
                    continue;
                good++;
                if (launch.LeavesAfterSeconds < back)
                    continue;
                flown++;
                back = launch.LeavesAfterSeconds + (launch.LeavesDockedTimeOut
                    ? grid.SpacingAfter(launch, spacingSeconds, spanSeconds) : spacingSeconds + launch.ExtraSeconds);
            }
            grid.landingsRead = null;
            grid.UsableShare = good / (double)StepsProbed;
            grid.MeanGapSeconds = StepsProbed * grid.PeriodSeconds / flown;
            return grid;
        }

        /// <summary>The mean time between two launches of the same flight when nothing is turned: the first station is in
        /// its recorded place once a lap, <paramref name="firstLapSeconds"/>, and it leaves on those laps on which the
        /// next one, with a lap of <paramref name="nextLapSeconds"/>, then stands within the
        /// <paramref name="windowSeconds"/> it is met in and the ship is back, <paramref name="spacingSeconds"/> after it
        /// last left. Counted, because two laps in a simple ratio line up more often
        /// or more rarely than by chance. Infinite when they do not. Pure.</summary>
        internal static double UnturnedMeanGapSeconds(
            double firstLapSeconds, double nextLapSeconds, double windowSeconds, double spacingSeconds = 0.0)
        {
            int fits = 0;
            double back = double.NegativeInfinity;
            for (int k = 1; k <= LapsCounted; k++)
                if (k * firstLapSeconds >= back
                    && Math.Abs(Math.IEEERemainder(k * firstLapSeconds, nextLapSeconds)) <= 0.5 * windowSeconds)
                {
                    fits++;
                    back = k * firstLapSeconds + spacingSeconds;
                }
            return fits > 0 ? LapsCounted * firstLapSeconds / fits : double.PositiveInfinity;
        }

        internal override bool TryReadLaunch(long step, out Launch launch)
        {
            launch = null;
            if (!legs[0].To.TryReadExactPass(step, out double leaves) || !legs[0].From.TakesTheShipAlong(leaves))
                return false;
            double[] waits = new double[legs.Length], down = new double[legs.Length];
            double at = leaves;
            for (int i = 1; i < legs.Length; i++)
            {
                bool fits = true;
                double mostCut = legs[i].MostCutSeconds;
                if (StandsBefore(i))
                {
                    if (!TryReadLanding(legs[i].Down, i, at, out down[i]))
                        return false;
                    at += down[i];
                    fits = fromTheGround[i].TryFind(at - SameInstantSeconds, out double passes);
                    waits[i] = WaitOf(passes - at);
                }
                else if (legs[i].To != null)
                    fits = TryReadWait(legs[i], at, mostCut, out waits[i]);
                else if (double.IsNaN(legs[i].WaitUT))
                    fits = legs[i].From.IsWhereAPathBegins(at, legs[i - 1].From.Radians(at));
                else
                    waits[i] = WaitOf(legs[i].From.NextToLeaveAt(at - mostCut) - at);
                if (!fits)
                    return false;
                at += waits[i];
            }
            if (!TryReadLanding(Landing?.Wait, legs.Length, at, out double landingSeconds))
                return false;
            launch = Make(leaves, waits, down, landingSeconds);
            return true;
        }

        // How long the ship goes round the orbit of `wait` until its landing place is back, `late` seconds later than recorded and
        // on a path turned with the station it left last before the way `before`. 0 for no such wait. False, with the pass that is
        // off by the least, when none fits.
        private bool TryReadLanding(LandingWait wait, int before, double late, out double seconds)
        {
            seconds = 0.0;
            if (wait == null)
                return true;
            StationTurn from = legs[Math.Max(0, Array.FindLastIndex(legs, before - 1, l => !double.IsNaN(l.WaitUT)))].From;
            double shift = late - from.Radians(late) / (2.0 * Math.PI) * daySeconds;
            if (landingsRead != null && landingsRead.TryGetValue((wait, shift), out (bool Fits, double Seconds) known))
            {
                seconds = known.Seconds;
                return known.Fits;
            }
            bool fits = wait.TryRead(shift, 0.0, out seconds, out _);
            if (!(seconds > 0.0))
                seconds = 0.0;
            if (landingsRead != null)
                landingsRead[(wait, shift)] = (fits, seconds);
            return fits;
        }

        // How long the ship stays docked past its recorded stay, or less than it (negative), for the first pass of the next
        // station at which the one it leaves takes it along. It is docked `offset` later than recorded and leaves out `mostCut`
        // seconds at most.
        internal static bool TryReadWait(in Leg leg, double offset, double mostCut, out double seconds)
        {
            seconds = 0.0;
            double from = offset - mostCut;
            StationOverhead to = leg.To;
            // A stretched orbit passes some seconds off the even steps.
            long first = PhaseGrid.Ceil(from, -to.BiasSeconds, to.PeriodSeconds) - 1;
            for (long k = first; k < first + PassesTried; k++)
            {
                if (!to.TryReadExactPass(k, out double leaves) || leaves < from - SameInstantSeconds || !leg.From.TakesTheShipAlong(leaves))
                    continue;
                seconds = WaitOf(leaves - offset);
                return true;
            }
            return false;
        }

        internal static double WaitOf(double seconds) => Math.Abs(seconds) > SameInstantSeconds ? seconds : 0.0;

        // `places`: where a launch saved earlier waits, by leg; null for the places of today.
        private StationsLaunch Make(double leaves, double[] waits, double[] down, double landingSeconds, double[] places = null)
        {
            var changes = new List<PathChange>();
            var arrives = new List<double>();
            if (docks[0] == 0)
                arrives.Add(leaves);
            double at = leaves;
            for (int i = 1; i < legs.Length; i++)
            {
                if (down[i] > 0.0)
                    changes.Add(new PathChange { AtUT = legs[i].Down.HoldUT, Seconds = down[i], LapSeconds = legs[i].Down.LapSeconds });
                at += down[i] + waits[i];
                if (legs[i].To != null)
                    arrives.Add(at);
                if (waits[i] != 0.0)
                    changes.Add(new PathChange
                    {
                        AtUT = places?[i] ?? legs[i].WaitUT, Seconds = waits[i], LapSeconds = StandsBefore(i) ? 0.0 : legs[i].From.PeriodSeconds,
                    });
            }
            if (landingSeconds > 0.0)
                changes.Add(new PathChange { AtUT = Landing.Wait.HoldUT, Seconds = landingSeconds, LapSeconds = Landing.Wait.LapSeconds });
            return new StationsLaunch(this, leaves, arrives.ToArray(), changes.ToArray(), landingSeconds);
        }

        internal override Launch Restore(
            double leavesAfterSeconds, LadderCircling circling, IReadOnlyList<LadderWait> later, out string problem)
        {
            problem = circling != null ? circling + ": " + StationLadder.WaitPlaceGone : null;
            var waits = new double[legs.Length];
            double[] places = Array.ConvertAll(legs, l => l.WaitUT);
            for (int i = 0; problem == null && i < (later?.Count ?? 0); i++)
            {
                LadderWait saved = later[i];
                double seconds = saved.Steps * saved.StepSeconds;
                // What it leaves out has to end before the undock too.
                int leg = saved.Kind != WaitKind.DockedLaps ? -1
                    : Array.FindIndex(legs, l => saved.AtUT > l.StayFromUT && Math.Max(saved.AtUT, saved.AtUT - seconds) < l.StayUntilUT);
                if (leg < 0)
                    problem = saved + ": " + StationLadder.WaitPlaceGone;
                else
                {
                    waits[leg] = seconds;
                    places[leg] = saved.AtUT;
                }
            }
            if (problem != null)
                return null;
            double late = leavesAfterSeconds;
            var down = new double[legs.Length];
            for (int i = 0; i < legs.Length; i++)
            {
                TryReadLanding(legs[i].Down, i, late, out down[i]);
                late += down[i] + waits[i];
            }
            TryReadLanding(Landing?.Wait, legs.Length, late, out double landingSeconds);
            return Make(leavesAfterSeconds, waits, down, landingSeconds, places);
        }

        /// <summary>True when a path that left <paramref name="offsetSeconds"/> later than recorded is turned by both as far, within
        /// <paramref name="radians"/>, with every station it leaves, and meets the one it ends at in the same place. Pure.</summary>
        internal static bool TurnAlike(TurnedStationsLaunch a, TurnedStationsLaunch b, double offsetSeconds, double radians)
            => TurnAlike(a.legs, b.legs, offsetSeconds, radians);

        /// <summary>The same of the ways of two flights. Pure.</summary>
        internal static bool TurnAlike(Leg[] a, Leg[] b, double offsetSeconds, double radians)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
                if (Math.Abs(Math.IEEERemainder(
                        a[i].From.Radians(offsetSeconds) - b[i].From.Radians(offsetSeconds), 2.0 * Math.PI)) > radians)
                    return false;
            // No path leaves the station a flight ends docked at.
            Leg ends = a[a.Length - 1], end = b[b.Length - 1];
            return (ends.To == null) == (end.To == null) && (ends.To == null
                || Math.Abs(Math.IEEERemainder(ends.To.TurnToStation(offsetSeconds) - end.To.TurnToStation(offsetSeconds), 2.0 * Math.PI)) <= radians);
        }

        private double LeftoverAt(int leg, double offsetSeconds) => legs[leg].To.LeftoverOrNaN(offsetSeconds);

        // The player's own interval holds from launch to launch, however short the run.
        internal override double SpacingAfter(Launch launch, double leastSeconds, double spanSeconds)
            => !launch.LeavesDockedTimeOut ? base.SpacingAfter(launch, leastSeconds, spanSeconds)
                : Math.Max(AskedSpacingSeconds, spanSeconds + launch.ExtraSeconds);

        internal override double TurnedSecondsAtStation(Launch launch)
            => legs[docks[0]].From.Radians(launch.ArrivesAfterSeconds) / (2.0 * Math.PI) * daySeconds;

        internal override long StepOf(double leavesAfterSeconds, double arrivesAfterSeconds) => base.StepOf(leavesAfterSeconds, leavesAfterSeconds);

        public override bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
            => legs[docks[0]].To.TryReadPass(offsetSeconds, out leftoverSeconds, out missMeters);

        public override double LeftoverOrNaN(double offsetSeconds) => LeftoverAt(docks[0], offsetSeconds);

        public override string ToString()
            => Words(legs) + (Landing != null ? " landing=[" + Landing.Wait + "]" : "") + " flown=" + UsableShare.ToString("F3", CultureInfo.InvariantCulture);

        /// <summary>The ways of a flight for a log line.</summary>
        internal static string Words(Leg[] legs)
            => string.Join(" then ", Array.ConvertAll(legs, l => (l.Down != null ? "down [" + l.Down + "] " : "") + "from [" + l.From + "]" + (l.To != null ? " to [" + l.To + "]" : " on")
                    + (l.MostCutSeconds > 0.0 ? " cut<=" + l.MostCutSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s" : "")));
    }
}
