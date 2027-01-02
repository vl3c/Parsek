using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>
    /// One stretch of a recording as a launch shows it: at game date <see cref="GameUT"/> + s it stands where the
    /// recording had it round its body at <see cref="RecordedUT"/> + s, turned by <see cref="TurnDegrees"/> eastward
    /// about the body's axis. The recorded place is meant in space, not over the ground: a ship on the ground of a body
    /// that has turned on by a quarter since then has a turn of 90 degrees. Its dates are those of the ship's clock, which is
    /// the game's but for <see cref="LaunchShip.Hurries"/>.
    /// </summary>
    internal struct LaunchStretch
    {
        internal double GameUT;
        internal double RecordedUT;
        internal double Seconds;
        internal double TurnDegrees;
        /// <summary>The body it is at, and how what was recorded there is turned before that, in the frame of the orbits: into
        /// the tilted orbit of a station (<c>MoonTurn.TiltsOf</c>). Null for none; <see cref="Orbit"/> has it already.</summary>
        internal string Body;
        internal TrajectoryMath.AxisTurn? Tilt;
        /// <summary>It stays at <see cref="RecordedUT"/> and goes round with the ground, from the turn it has at
        /// <see cref="GameUT"/> on: the launch waits there for longer than was recorded.</summary>
        internal bool Stands;
        /// <summary>With <see cref="Stands"/>: it does not go round with the ground, it hangs at that place in space.</summary>
        internal bool InSpace;
        /// <summary>Flown in place of what was recorded, read at the recorded dates too: more laps than recorded, a coast
        /// aimed anew, or the last orbit after the recording ended. Null for the recording itself.</summary>
        internal OrbitSegment? Orbit;
        /// <summary>The station it is drawn from in place of its own path; null for none. With <see cref="Stands"/> it is docked
        /// there.</summary>
        internal LaunchSide AtStation;

        internal double UntilUT => GameUT + Seconds;

        internal double RecordedAt(double gameUT) => Stands ? RecordedUT : RecordedUT + (gameUT - GameUT);

        /// <summary>The turn at a date, for a body that turns once in <paramref name="rotationPeriodSeconds"/>.</summary>
        internal double TurnAt(double gameUT, double rotationPeriodSeconds)
            => Stands && !InSpace ? TurnDegrees + 360.0 * ((gameUT - GameUT) / rotationPeriodSeconds) : TurnDegrees;

        internal const double SameDegrees = 1e-6;

        internal static bool IsSameTilt(in TrajectoryMath.AxisTurn? a, in TrajectoryMath.AxisTurn? b)
        {
            if (!a.HasValue || !b.HasValue)
                return a.HasValue == b.HasValue;
            a.Value.Inverse().After(b.Value).ToAxisPlace(out _, out _, out double degrees);
            return Math.Abs(degrees) < SameDegrees;
        }
    }

    /// <summary>A recording in one launch. Between two stretches, and outside them, it is not drawn.</summary>
    internal sealed class LaunchShip
    {
        internal string RecordingId;
        internal readonly List<LaunchStretch> Stretches = new List<LaunchStretch>();
        /// <summary>Where it flies faster or slower to meet a station: its clock is the game's and <see cref="StationHurry.At"/>.</summary>
        internal readonly List<StationHurry> Hurries = new List<StationHurry>();
        /// <summary>Where it begins to go round an orbit beside it, still at the station it left; null for nowhere.</summary>
        internal ShipAside? BeginsAside;

        /// <param name="clockUT">What the clock of the ship says, which its stretches go by.</param>
        internal bool TryAt(double clockUT, out LaunchStretch stretch)
        {
            foreach (LaunchStretch s in Stretches)
            {
                stretch = s;
                if (clockUT >= s.GameUT && clockUT <= s.UntilUT)
                    return true;
            }
            stretch = default(LaunchStretch);
            return false;
        }
    }

    /// <summary>How one launch of a looped mission is drawn, for whoever has the recordings and none of the loop code.</summary>
    internal sealed class DrawnLaunch
    {
        internal string TreeId;
        internal long Number;
        internal double LaunchUT;
        /// <summary>When nothing of it is drawn any more.</summary>
        internal double EndUT;
        internal readonly List<LaunchShip> Ships = new List<LaunchShip>();
        /// <summary>The turns there are of what was recorded at a body (<see cref="LaunchStretch.Tilt"/>), in the order they are first
        /// flown: none for a body where nothing is turned, and one that is null where that is so at one time and not at another.</summary>
        internal readonly List<KeyValuePair<string, TrajectoryMath.AxisTurn?>> Tilts = new List<KeyValuePair<string, TrajectoryMath.AxisTurn?>>();

        /// <summary>Which of the turns of its body a stretch has, from 0.</summary>
        internal int TiltNumberOf(in LaunchStretch stretch)
        {
            int number = 0;
            foreach (KeyValuePair<string, TrajectoryMath.AxisTurn?> tilt in Tilts)
            {
                if (tilt.Key != stretch.Body || !HasTurnOfItsBody(stretch))
                    continue;
                if (LaunchStretch.IsSameTilt(tilt.Value, stretch.Tilt))
                    return number;
                number++;
            }
            return 0;
        }

        /// <summary>An orbit has its turn already, but the station's side of an aimed coast goes with the launch's.</summary>
        internal static bool HasTurnOfItsBody(in LaunchStretch stretch) => stretch.Body != null && (!stretch.Orbit.HasValue || stretch.AtStation != null);
    }

    /// <summary>
    /// Tells how a launch is drawn (<see cref="DrawnLaunch"/>), or why that cannot be said. It knows no rule of the loop
    /// clock: it asks the clock and the turn-back the map asks, at the dates where something may change, and halves the
    /// time between two that differ. A stretch the game draws from a real station is told beside it (<see cref="LaunchSide"/>).
    /// Pure over its arguments, but for the searches a launch list may make when it is asked for a later launch.
    /// </summary>
    internal sealed partial class LaunchStretchReader
    {
        internal const string OtherMission = "ship-of-another-mission";
        internal const string FinishesEarlier = "finishes-an-earlier-run";
        internal const string SeveralShips = "several-ships";
        internal const string Overlaps = "shorter-than-the-flight";
        internal const string HidesParts = "hides-parts";
        internal const string NoLaunch = "no-such-launch";
        internal const string LeftOut = "left-out";
        internal const string NothingShown = "nothing-shown";
        // Followed by the recording and the recorded date.
        internal const string BesideAnother = "beside-another-ship";
        internal const string Tilted = "tilted-turn";
        internal const string TurnsAndWaits = "turns-while-it-waits";
        internal const string BetweenBodies = "waits-between-two-bodies";
        internal const string HurriesAndWaits = "hurries-while-it-waits";
        internal const string HurriesTooMuch = "hurries-too-much";
        internal const string SpreadsTheStep = "takes-the-step-up-on-its-samples";
        internal const string TooManyParts = "too-many-parts";

        /// <summary>Two dates show the same stretch when they are this close: less than a metre on the fastest path near
        /// a planet, and well over the last digit of a date.</summary>
        private const double SameSeconds = 1e-4;
        // An aimed launch meets its station to within some ten thousandths of a second, and the ship makes them up on its way:
        // at most about two metres along its path. That is not said.
        private const double MostHurrySeconds = 1e-3;
        private const double SameDegrees = LaunchStretch.SameDegrees;
        /// <summary>How closely the date of a change is found.</summary>
        private const double EdgeSeconds = 1e-3;
        private const int MostParts = 4000;
        /// <summary>The most stretches of one ship that another game reads.</summary>
        internal const int MostStretches = 200;
        /// <summary>The most orbits of one launch that another game reads.</summary>
        internal const int MostOrbits = 1000;
        /// <summary>The most parts of one ship that another game is told to leave out.</summary>
        internal const int MostHiddenParts = 2000;
        /// <summary>The most turns of a launch that another game reads.</summary>
        internal const int MostTilts = 10;

        private readonly GhostPlaybackLogic.LoopUnit unit;
        private readonly GhostPlaybackLogic.LoopUnitSet units;
        private readonly IReadOnlyList<Recording> rows;
        private readonly IBodyInfo bodies;
        private readonly LoopTurnBackBodiesCache turnBodies = new LoopTurnBackBodiesCache();
        private long launch;
        private double nowUT;
        private string refusal;
        private bool betweenBodies;
        private ShipAside? beginsAside;
        private BodyFixedTurn anchoredShift;

        private LaunchStretchReader(in GhostPlaybackLogic.LoopUnit unit, GhostPlaybackLogic.LoopUnitSet units,
            IReadOnlyList<Recording> rows, IBodyInfo bodies)
        {
            this.unit = unit;
            this.units = units;
            this.rows = rows;
            this.bodies = bodies;
        }

        // How this launch of a tour draws the recordings; null on every other loop.
        private ILaunchPath path;

        /// <param name="units">The set <paramref name="unit"/> is of.</param>
        /// <param name="rows">What the scenes draw (<see cref="PlaybackRows.All"/>): with what is drawn past the end of a
        /// recording.</param>
        /// <param name="tree">The flight; without it nothing is known to leave a station.</param>
        /// <param name="finishes">The unit is that of a run the loop finishes, made before its stations were pushed.</param>
        internal static bool TryRead(Mission mission, in GhostPlaybackLogic.LoopUnit unit, GhostPlaybackLogic.LoopUnitSet units,
            IReadOnlyList<Recording> rows, IBodyInfo bodies, long launch, double nowUT, out DrawnLaunch drawn, out string why, RecordingTree tree = null, bool finishes = false)
        {
            drawn = null;
            why = WhyNoLaunchIsSaid(mission, unit, rows, nowUT);
            if (why != null)
                return false;
            double from = unit.Launches.LaunchUT(launch);
            if (double.IsNaN(from))
                why = NoLaunch;
            else if (unit.Launches.LeavesOut(launch))
                why = LeftOut;
            if (why != null)
                return false;
            drawn = ReadOnce(unit, units, rows, bodies, launch, nowUT, tree, finishes, from, true, out bool goesOver, out why);
            // Its way over to a new path can take more arcs than are read: better it is on that path at once than not there at all.
            if (why != null && goesOver)
            {
                ParsekLog.VerboseOnChange("RaceExport", "way-over-untold." + mission.Id, from.ToString("R", CultureInfo.InvariantCulture), string.Format(CultureInfo.InvariantCulture,
                    "told without its way over to its new path: mission={0} at={1:F0} reason={2}", mission.Id, from, why));
                drawn = ReadOnce(unit, units, rows, bodies, launch, nowUT, tree, finishes, from, false, out _, out why);
            }
            return why == null;
        }

        private static DrawnLaunch ReadOnce(in GhostPlaybackLogic.LoopUnit unit, GhostPlaybackLogic.LoopUnitSet units, IReadOnlyList<Recording> rows,
            IBodyInfo bodies, long launch, double nowUT, RecordingTree tree, bool finishes, double from, bool tellsWaysOver, out bool goesOver, out string why)
        {
            var reader = new LaunchStretchReader(unit, units, rows, bodies)
            {
                launch = launch, tree = tree, nowUT = nowUT, fliesOn = finishes, path = unit.PathOf(launch)?.Beside(), tellsWaysOver = tellsWaysOver,
            };
            reader.ReadTheWayItLeftOn();
            DrawnLaunch drawn;
            using (PlaybackRows.ShowAs(rows))
            using (units.BesideStations?.ReadAhead(nowUT))
                drawn = reader.Read(from);
            goesOver = reader.GoesOver || reader.left?.GoesOver == true;
            why = reader.refusal ?? (drawn.Ships.Count == 0 ? NothingShown : null);
            return why == null ? drawn : null;
        }

        /// <summary>What holds for every launch of the loop that leaves by <paramref name="unit"/>. The run it finishes first at
        /// <paramref name="nowUT"/> has a unit of its own (<see cref="LaunchList"/>).</summary>
        internal static string WhyNoLaunchIsSaid(
            Mission mission, in GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<Recording> rows, double nowUT)
        {
            if (mission.IncludedForeignDockLinkIds.Count > 0)
                return OtherMission;
            if (unit.EarlierRun != null && nowUT < unit.EarlierRun.UntilUT)
                return FinishesEarlier;
            if (unit.Ships != null || unit.Parted.Count > 0)
                return SeveralShips;
            if (GhostPlaybackLogic.UnitMemberOverlaps(unit))
                return Overlaps;
            foreach (int index in unit.MemberIndices)
            {
                if (index < 0 || index >= rows.Count || rows[index] == null)
                    return OtherMission;
                if (unit.TryGetMemberHiddenPartPids(index, out HashSet<uint> hidden) && hidden.Count > MostHiddenParts)
                    return HidesParts;
            }
            return null;
        }

        private DrawnLaunch Read(double launchUT)
        {
            var drawn = new DrawnLaunch { TreeId = rows[unit.MemberIndices[0]].TreeId, Number = launch, LaunchUT = launchUT, EndUT = launchUT };
            double next = unit.Launches.NextLaunchUT(launchUT + 1.0);
            double end = unit.Launches.EndUT(launch) + (unit.RenderSpanEndUT - unit.SpanEndUT);
            if (!double.IsNaN(next) && !double.IsInfinity(next))
                end = Math.Max(end, next);
            List<ClockPart> clock = ReadClock(launchUT, end);
            PartWhereItDocks(clock);
            foreach (int index in ShownRows())
            {
                // A further ship of the flight has rows of its own for the same recordings.
                var ship = new LaunchShip { RecordingId = ShipRowId.Recorded(rows[index].RecordingId) };
                hurries = ship.Hurries;
                beginsAside = null;
                if (left != null)
                {
                    left.hurries = hurries;
                    left.beginsAside = null;
                }
                List<ShownPart> parts = ReadParts(index, clock);
                PutOnItsClock(parts);
                if (refusal != null)
                    return drawn;
                JoinLaps(parts);
                foreach (ShownPart part in parts)
                    AddTo(ship.Stretches, part);
                ReadPlaces(index, ship.Stretches);
                left?.ReadPlaces(index, ship.Stretches);
                refusal = refusal ?? left?.refusal;
                if (refusal != null)
                    return drawn;
                if (ship.Stretches.Count > MostStretches)
                {
                    refusal = TooManyParts;
                    return drawn;
                }
                if (ship.Stretches.Count == 0)
                    continue;
                ship.BeginsAside = left?.beginsAside ?? beginsAside;
                drawn.EndUT = Math.Max(drawn.EndUT, StationHurry.WhenAt(ship.Hurries, ship.Stretches[ship.Stretches.Count - 1].UntilUT));
                drawn.Ships.Add(ship);
            }
            if (OrbitsOf(drawn) > MostOrbits)
                refusal = TooManyParts;
            else
                ReadTilts(drawn);
            return drawn;
        }

        /// <summary>How many orbits a launch is told with, at most: those of its ships, and those of the stations
        /// beside them. Pure.</summary>
        internal static int OrbitsOf(DrawnLaunch drawn)
        {
            var orbits = new HashSet<(string, double, double, double, double, double, double, double)>();
            var sides = new HashSet<LaunchSide>();
            foreach (LaunchShip ship in drawn.Ships)
                foreach (LaunchStretch stretch in ship.Stretches)
                {
                    if (stretch.Orbit is OrbitSegment o)
                        orbits.Add((o.bodyName, o.semiMajorAxis, o.eccentricity, o.inclination, o.longitudeOfAscendingNode, o.argumentOfPeriapsis, o.meanAnomalyAtEpoch, o.epoch));
                    for (LaunchSide side = stretch.AtStation; side != null; side = side.From)
                        sides.Add(side);
                }
            return orbits.Count + sides.Count;
        }

        // No ship stands on ground that is turned: the ground turns about the pole.
        private void ReadTilts(DrawnLaunch drawn)
        {
            foreach (LaunchShip ship in drawn.Ships)
                foreach (LaunchStretch stretch in ship.Stretches)
                {
                    if (!DrawnLaunch.HasTurnOfItsBody(stretch))
                        continue;
                    if (!drawn.Tilts.Exists(t => t.Key == stretch.Body && LaunchStretch.IsSameTilt(t.Value, stretch.Tilt)))
                        drawn.Tilts.Add(new KeyValuePair<string, TrajectoryMath.AxisTurn?>(stretch.Body, stretch.Tilt));
                    if (stretch.Tilt.HasValue && stretch.Stands && !stretch.InSpace)
                        refusal = refusal ?? Tilted + ":" + ship.RecordingId + "@" + stretch.RecordedUT.ToString("F1", CultureInfo.InvariantCulture);
                }
            drawn.Tilts.RemoveAll(t => !t.Value.HasValue && drawn.Tilts.FindAll(o => o.Key == t.Key).Count == 1);
            if (drawn.Tilts.Count > MostTilts)
                refusal = refusal ?? Tilted;
        }

        // The members, and the dropped stages that fall with them.
        private IEnumerable<int> ShownRows()
        {
            var members = new HashSet<int>(unit.MemberIndices);
            foreach (int index in unit.MemberIndices)
                yield return index;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] != null && !members.Contains(i) && members.Contains(rows[i].LoopSyncParentIdx)
                    && !unit.Launches.LeavesOutDroppedStage(i, launch))
                    yield return i;
        }

        // ------------------------------------------------------------------ the clock

        /// <summary>From <see cref="FromUT"/> on the loop's clock runs with the game's, or stands.</summary>
        private struct ClockPart
        {
            internal double FromUT, UntilUT, HeadUT;
            internal bool Stands;
            /// <summary>Above 0 it runs the same lap again and again, each this long: a ship may circle a planet some ten
            /// thousand times before its window.</summary>
            internal double LapSeconds;
        }

        private bool TryHead(double ut, out double head)
            => GhostPlaybackLogic.TryComputeUnitLoopUT(At(ut).unit, ut, out head, out long cycle, out bool waits) && cycle == launch && !waits;

        private List<ClockPart> ReadClock(double fromUT, double untilUT)
        {
            var parts = new List<ClockPart>();
            double at = fromUT;
            while (at < untilUT - EdgeSeconds)
            {
                double start = at + 0.5 * EdgeSeconds, head, soon;
                if (!TryHead(start, out head) || !TryHead(start + EdgeSeconds, out soon))
                    break;
                bool stands = Math.Abs(soon - head) < 0.5 * EdgeSeconds;
                double good = start, step = 1.0;
                while (good < untilUT && Goes(good + step))
                {
                    good += step;
                    step *= 2.0;
                }
                double bad = good + step;
                while (bad - good > SameSeconds)
                {
                    double middle = 0.5 * (good + bad);
                    if (Goes(middle)) good = middle; else bad = middle;
                }
                parts.Add(new ClockPart { FromUT = at, UntilUT = Math.Min(good, untilUT), HeadUT = stands ? head : head - (start - at), Stands = stands });
                at = MoreLaps(parts, bad, untilUT);
                if (parts.Count > MostParts)
                {
                    refusal = TooManyParts;
                    break;
                }

                bool Goes(double ut)
                {
                    double then;
                    return TryHead(ut, out then) && Math.Abs(then - head - (stands ? 0.0 : ut - start)) < SameSeconds;
                }
            }
            return parts;
        }

        // Two laps alike, and the last part goes on for as many more as there are. Returns when it ends.
        private double MoreLaps(List<ClockPart> parts, double endUT, double untilUT)
        {
            int last = parts.Count - 1;
            if (last < 1 || parts[last].Stands || parts[last - 1].Stands || Math.Abs(parts[last].HeadUT - parts[last - 1].HeadUT) > 2.0 * SameSeconds)
                return endUT;
            ClockPart laps = parts[last];
            double fromUT = laps.FromUT, lap = endUT - fromUT;
            if (Math.Abs(fromUT - parts[last - 1].FromUT - lap) > 2.0 * SameSeconds || !(lap > 4.0 * EdgeSeconds))
                return endUT;
            long good = 1, step = 1;
            while (IsLap(good + step))
            {
                good += step;
                step *= 2;
            }
            for (long bad = good + step; bad - good > 1;)
            {
                long middle = good + (bad - good) / 2;
                if (IsLap(middle)) good = middle; else bad = middle;
            }
            if (good == 1)
                return endUT;
            laps.LapSeconds = lap;
            laps.UntilUT = fromUT + good * lap;
            parts[last] = laps;
            return laps.UntilUT;

            // Whether lap number k is there from its start to its end. The further off it is, the closer it tells how long one takes.
            bool IsLap(long k)
            {
                double start = fromUT + (k - 1) * lap, edge = 2.0 * EdgeSeconds, first, between, end;
                if (start + lap > untilUT || !TryHead(start + edge, out first) || !TryHead(start + 0.381966 * lap, out between)
                    || !TryHead(start + lap - edge, out end))
                    return false;
                double late = edge - (first - laps.HeadUT);
                if (Math.Abs(late) > 10.0 * SameSeconds || Math.Abs(between - first - (0.381966 * lap - edge)) > SameSeconds
                    || Math.Abs(end - first - (lap - 2.0 * edge)) > SameSeconds)
                    return false;
                if (k > good)
                    lap += late / (k - 1);
                return true;
            }
        }

        // Only on an orbit of the same lap is a ship round again when the clock is: a second one that circles further out goes back
        // on its own path with every lap.
        private bool FliesOneOrbitAllLap(int index, ClockPart laps, List<double> changes)
        {
            ShownAt first = LookAt(index, laps.FromUT + EdgeSeconds);
            if (first.IsDrawn && !(first.On.HasValue && Math.Abs(Math.IEEERemainder(laps.LapSeconds, LapSeconds(first.On.Value))) < SameSeconds))
                return false;
            foreach (double change in changes)
            {
                double ut = laps.FromUT + (change - laps.HeadUT);
                if (ut <= laps.FromUT + 2.0 * EdgeSeconds || ut >= laps.FromUT + laps.LapSeconds - 2.0 * EdgeSeconds)
                    continue;
                if (!IsSame(first, LookAt(index, ut - EdgeSeconds), out Going before) || before != Going.On
                    || !IsSame(first, LookAt(index, ut + EdgeSeconds), out Going after) || after != Going.On)
                    return false;
            }
            return true;
        }

        // The laps one by one, for a ship that does more in a lap than fly round one orbit.
        private static List<ClockPart> LapByLap(List<ClockPart> clock, Predicate<ClockPart> which)
        {
            if (!clock.Exists(p => p.LapSeconds > 0.0 && which(p)))
                return clock;
            var all = new List<ClockPart>();
            foreach (ClockPart part in clock)
            {
                if (!(part.LapSeconds > 0.0) || !which(part))
                {
                    all.Add(part);
                    continue;
                }
                long laps = (long)Math.Round((part.UntilUT - part.FromUT) / part.LapSeconds);
                for (long k = 0; k < laps && all.Count <= MostParts; k++)
                    all.Add(new ClockPart { FromUT = part.FromUT + k * part.LapSeconds, UntilUT = part.FromUT + (k + 1) * part.LapSeconds, HeadUT = part.HeadUT });
            }
            return all;
        }

        // ------------------------------------------------------------------ one recording

        /// <summary>How the game draws a recording at one date.</summary>
        private struct ShownAt
        {
            internal double UT;
            internal bool IsDrawn;
            internal double RecordedUT;
            internal double TurnDegrees;
            internal double DegreesPerSecond; // of the body
            internal string Body;
            internal TrajectoryMath.AxisTurn? Tilt; // of what was recorded, in space
            internal OrbitSegment? On;
            internal bool OnItsOwn; // of the launch, not of the recording
            internal bool IsBetweenBodies;
            internal LaunchSide AtStation;
            internal bool IsDocked;

            // From where it was over the ground.
            internal double GroundTurn => TurnDegrees - (UT - RecordedUT) * DegreesPerSecond;
        }

        private struct ShownPart
        {
            internal ShownAt From;
            internal double FromUT, UntilUT;
            internal Going How;
            internal bool Stands => How != Going.On;
        }

        // How a ship goes from one date to a later one: with the dates of its recording, or it stays at one of them, with the
        // ground or in space.
        private enum Going { On, WithTheGround, InSpace }

        private List<ShownPart> ReadParts(int index, List<ClockPart> clock)
        {
            var parts = new List<ShownPart>();
            List<double> changes = Changes(index);
            clock = LapByLap(clock, p => !FliesOneOrbitAllLap(index, p, changes));
            if (clock.Count > MostParts)
                refusal = TooManyParts;
            for (int c = 0; c < clock.Count && refusal == null; c++)
            {
                ClockPart now = clock[c];
                // A ship may be held at its last place while the clock goes on, and fall on after it has ended.
                double until = c + 1 < clock.Count ? clock[c + 1].FromUT : now.UntilUT;
                var dates = new List<double> { now.FromUT };
                if (!now.Stands)
                    foreach (double change in changes)
                    {
                        double ut = WhenItIsAt(index, now.FromUT + (change - now.HeadUT));
                        if (ut > dates[dates.Count - 1] + EdgeSeconds && ut < until - EdgeSeconds)
                            dates.Add(ut);
                    }
                dates.Add(until);
                for (int d = 0; d + 1 < dates.Count && refusal == null; d++)
                {
                    if (dates[d + 1] - dates[d] < 2.0 * SameSeconds)
                        continue;
                    Split(index, dates[d], LookAt(index, dates[d] + 0.5 * SameSeconds), dates[d + 1], LookAt(index, dates[d + 1] - 0.5 * SameSeconds), parts);
                }
            }
            return parts;
        }

        private static List<double> RecordedChanges(Recording rec)
        {
            var at = new List<double> { rec.StartUT, rec.EndUT, GhostPlaybackEngine.ResolveGhostActivationStartUT(rec) };
            if (rec.Points.Count > 0)
            {
                at.Add(rec.Points[0].ut);
                at.Add(rec.Points[rec.Points.Count - 1].ut);
            }
            AddOrbits(rec.OrbitSegments, at);
            foreach (TrackSection section in rec.TrackSections)
            {
                at.Add(section.startUT);
                at.Add(section.endUT);
                AddOrbits(section.checkpoints, at);
            }
            at.Sort();
            return at;
        }

        private static void AddOrbits(List<OrbitSegment> orbits, List<double> at)
        {
            for (int i = 0; orbits != null && i < orbits.Count; i++)
            {
                at.Add(orbits[i].startUT);
                at.Add(orbits[i].endUT);
            }
        }

        private void Split(int index, double fromUT, in ShownAt first, double untilUT, in ShownAt last, List<ShownPart> parts)
        {
            if (refusal != null)
                return;
            if (parts.Count > MostParts)
            {
                refusal = TooManyParts;
                return;
            }
            ShownAt middle = LookAt(index, 0.5 * (fromUT + untilUT));
            if (IsSame(first, middle, out Going how) && IsSame(middle, last, out Going still) && how == still
                && GoesTheSameWayBetween(index, fromUT, first, untilUT, how))
            {
                if (first.IsDrawn)
                {
                    ShownAt from = first;
                    from.OnItsOwn |= how == Going.On && IsLapsLater(first, last);
                    parts.Add(new ShownPart { From = from, FromUT = fromUT, UntilUT = untilUT, How = how });
                }
                return;
            }
            if (untilUT - fromUT < EdgeSeconds)
                return;
            Split(index, fromUT, first, middle.UT, middle, parts);
            Split(index, middle.UT, middle, untilUT, last, parts);
        }

        // On a closed orbit whole laps between the dates looked at read as a ship that waits, or the other way round. A date at
        // no even part of the time between them tells.
        private bool GoesTheSameWayBetween(int index, double fromUT, in ShownAt first, double untilUT, Going how)
            => !first.IsDrawn || !first.On.HasValue || !(LapSeconds(first.On.Value) < untilUT - fromUT)
                || (IsSame(first, LookAt(index, fromUT + 0.381966 * (untilUT - fromUT)), out Going between) && between == how);

        // The recorded lap again on the clock, and the ship further round the same orbit.
        private bool IsLapsLater(in ShownAt a, in ShownAt b)
        {
            if (!a.On.HasValue || !b.On.HasValue || Math.Abs(a.RecordedUT - b.RecordedUT) < SameSeconds)
                return false;
            double apart = (ClockUT(b.UT) - b.RecordedUT) - (ClockUT(a.UT) - a.RecordedUT);
            double lap = LapSeconds(a.On.Value);
            return lap > 0.0 && Math.Abs(apart) >= SameSeconds && Math.Abs(Math.IEEERemainder(apart, lap)) < SameSeconds;
        }

        private bool IsSame(in ShownAt a, in ShownAt b, out Going how)
        {
            how = Going.On;
            if (a.IsDrawn != b.IsDrawn)
                return false;
            if (!a.IsDrawn)
                return true;
            if (a.AtStation != b.AtStation || a.IsDocked != b.IsDocked)
                return false;
            if (a.IsDocked)
            {
                how = Going.InSpace;
                return true;
            }
            if (a.Body != b.Body || !LaunchStretch.IsSameTilt(a.Tilt, b.Tilt) || a.On.HasValue != b.On.HasValue || a.OnItsOwn != b.OnItsOwn || (a.On.HasValue && !IsSameOrbit(a.On.Value, b.On.Value)))
                return false;
            if (Math.Abs((ClockUT(b.UT) - b.RecordedUT) - (ClockUT(a.UT) - a.RecordedUT)) < SameSeconds || IsLapsLater(a, b))
                return IsSameTurn(a.TurnDegrees, b.TurnDegrees);
            if (Math.Abs(a.RecordedUT - b.RecordedUT) >= SameSeconds)
                return false;
            if (Math.Abs(ClockUT(b.UT) - ClockUT(a.UT) - (b.UT - a.UT)) >= SameSeconds)
                refusal = refusal ?? HurriesAndWaits;
            // Where nothing was recorded from one body to the next the game has the ship on the line between two samples, each
            // over its own body: that is another place on every date, and none the ship was ever at.
            if (a.IsBetweenBodies)
                refusal = refusal ?? BetweenBodies;
            how = IsSameTurn(a.GroundTurn, b.GroundTurn) ? Going.WithTheGround : Going.InSpace;
            if (how == Going.InSpace && !IsSameTurn(a.TurnDegrees, b.TurnDegrees))
                refusal = refusal ?? TurnsAndWaits;
            return true;
        }

        private static bool IsSameTurn(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 360.0)) < SameDegrees;

        private static bool IsSameOrbit(in OrbitSegment a, in OrbitSegment b)
            => a.bodyName == b.bodyName && a.semiMajorAxis == b.semiMajorAxis && a.eccentricity == b.eccentricity && a.inclination == b.inclination
                && a.longitudeOfAscendingNode == b.longitudeOfAscendingNode && a.argumentOfPeriapsis == b.argumentOfPeriapsis
                && a.meanAnomalyAtEpoch == b.meanAnomalyAtEpoch && a.epoch == b.epoch;

        // ------------------------------------------------------------------ what the game says

        private ShownAt LookAt(int index, double ut)
        {
            if (ut < leftUntilUT)
            {
                ShownAt onItsWay = left.LookAt(index, ut);
                refusal = refusal ?? left.refusal;
                return onItsWay;
            }
            var look = new ShownAt { UT = ut };
            Recording rec = rows[index];
            double at;
            if (refusal != null || TryLookDocked(index, ut, ref look))
                return look;
            if (!TryHurriedUT(index, rec, ut, out at, out bool isDrawn))
                isDrawn = TrySampleUT(index, rec, ut, out at);
            if (!isDrawn || at < GhostPlaybackEngine.ResolveGhostActivationStartUT(rec))
                return look;
            LoopTurnBack turn = GhostPlaybackLogic.ResolveSampleLoopTurnBack(index, ut, at, rows, units, turnBodies, CoastLeadClock.Flight);
            IPlaybackTrajectory flown = unit.FliesAimedOrbits ? OfTheWindow(index, rec) : GhostPlaybackLogic.AimedCopyTrajectory(unit, rec, ut, GhostPlaybackLogic.PrimaryCopyCycle);
            IPlaybackTrajectory leaving = LeavesAndArrives(index, flown);
            IPlaybackTrajectory drawn = ReaimedTrajectory.DrawnSourceAt(CrossOverOf(index)?.TrajectoryOf(leaving) ?? leaving, at);
            turn.TurnedConicBodies = ReaimedPieceTrajectory.TurnedConicBodiesOf(drawn);
            string body;
            BodyFixedTurn shift;
            betweenBodies = false;
            // The clock stands and the ship goes round an orbit from the place it is held at: one part on that orbit.
            bool isBeside = false;
            string why = turn.Circling != null ? ReadCircling(drawn, turn.Circling, at, turn, out look.On, out body, out shift)
                : WhereItIsRead(drawn, at, turn, index, out look.On, out body, out shift, out isBeside);
            if (why != null)
                return Refuse(look, why, rec, at);
            // Nowhere to put it, so no scene does.
            if (body == null)
                return look;
            look.Body = body;
            if (turn.Circling != null && !beginsAside.HasValue)
                beginsAside = turn.Circling.AsideFrom(ut - turn.Circling.LeadSeconds);
            if (!TryReadTilt(turn, shift, body, at, look.On.HasValue, out look.Tilt))
                return Refuse(look, Tilted, rec, at);
            if (look.On.HasValue && look.Tilt.HasValue)
            {
                look.On = look.Tilt.Value.Turn(look.On.Value);
                look.Tilt = null;
            }
            double day = bodies.RotationPeriod(body);
            look.IsDrawn = true;
            look.DegreesPerSecond = day > 0.0 ? 360.0 / day : 0.0;
            look.TurnDegrees = Math.IEEERemainder((ut - at - shift.Seconds) * look.DegreesPerSecond, 360.0);
            look.RecordedUT = turn.Circling != null ? turn.Circling.OrbitUT : look.On.HasValue ? turn.OrbitUT(at) : at;
            look.IsBetweenBodies = betweenBodies;
            double further;
            if (look.On.HasValue && TryRecordedTurned(rec, look.On.Value, look.RecordedUT, out OrbitSegment recorded, out further))
            {
                look.On = recorded;
                look.TurnDegrees = Math.IEEERemainder(look.TurnDegrees + further, 360.0);
            }
            if (!look.On.HasValue && TryLookLeaving(index, drawn, ut, at, look, out look.AtStation))
                isBeside = false;
            // Without the real station the ship is turned with the recorded one.
            if (isBeside)
            {
                look.TurnDegrees = Math.IEEERemainder((ut - at - anchoredShift.Seconds) * look.DegreesPerSecond, 360.0);
                if (!TryReadTilt(turn, anchoredShift, body, at, false, out look.Tilt))
                    return Refuse(look, Tilted, rec, at);
            }
            LaunchSide leaves = look.AtStation;
            LookAtItsApproach(index, ut, at, ref look);
            // A place on the way to or from a station is known by samples. One that is led in may still be on its orbit, which is told then.
            if (look.AtStation != null && ((look.On.HasValue && unit.StationApproachOf(index)?.FramesAlongOrbit != true) || !IsComingFrom(index, at, leaves, look.AtStation)))
                return Refuse(look, BesideAnother, rec, at);
            if (turn.Circling == null)
            {
                // Its samples are moved with it, as for a coast it is aimed on, and the way over is what comes last.
                bool isOnASample = !look.On.HasValue && look.AtStation == null;
                LookWhereItLeaves(index, ut, at, ref look);
                LookWhereItArrives(index, ut, at, ref look);
                LookWhereItIsAimed(index, ut, at, ref look);
                LookOnItsWayDown(index, ut, at, ref look);
                LookPastAMoon(index, ut, at, ref look);
                if (isOnASample && !TryLookOnItsCoast(index, leaving, turn, isBeside ? anchoredShift : shift, ut, at, ref look))
                    return Refuse(look, Tilted, rec, at);
            }
            // Round an orbit while the clock stands, the ship comes past the end of it or of the recording.
            look.OnItsOwn = look.On.HasValue && !(turn.Circling == null && ReferenceEquals(drawn, rec) && turn.CoastLeadSeconds == 0.0 && at <= rec.Flown.EndUT + SameSeconds)
                && !IsRecorded(rec, look.On.Value, look.RecordedUT);
            return look;
        }

        /// <summary>How the recording is turned before it is turned about the pole: by the trajectory of the launch, which hands
        /// its orbits out turned, or as it is placed. False where the ground a turn is said over is not known.</summary>
        private bool TryReadTilt(in LoopTurnBack turn, in BodyFixedTurn shift, string body, double at, bool isOnOrbit, out TrajectoryMath.AxisTurn? tilt)
        {
            tilt = !isOnOrbit && turn.TurnedConicBodies.Tilts != null && turn.TurnedConicBodies.Tilts.TryGetValue(body, out ITiltedTurn handedOut) ? handedOut.Whole : (TrajectoryMath.AxisTurn?)null;
            if (!shift.Tilts)
                return true;
            // Said over the ground as it stands at that date: said in space it is the same at every date.
            TrajectoryMath.BoundaryFrame.BodyRotation? ground = Stations?.BodyRotationOf(body);
            if (!ground.HasValue || !shift.At(at).TryGetTilt(out TrajectoryMath.AxisTurn overGround))
                return false;
            TrajectoryMath.AxisTurn placed = overGround.InFrameAt(-TrajectoryMath.BoundaryFrame.RotationAngleDegAt(ground.Value, at));
            tilt = tilt.HasValue ? placed.After(tilt.Value) : placed;
            return true;
        }

        private ShownAt Refuse(ShownAt look, string why, Recording rec, double at)
        {
            refusal = refusal ?? string.Format(CultureInfo.InvariantCulture, "{0}:{1}@{2:F1}", why, rec.RecordingId, at);
            return look;
        }

        // A window's own trajectory of a recording, or that of a tour's launch, which every scene draws it from.
        private IPlaybackTrajectory OfTheWindow(int index, Recording rec)
        {
            if (ofTheWindow.TryGetValue(index, out IPlaybackTrajectory known))
                return known;
            if (unit.DrawsEachLaunch)
                return ofTheWindow[index] = path?.Of(index, rec) ?? rec;
            ReaimMissionPlan plan = unit.ReaimPlan.Value;
            IPlaybackTrajectory drawn = rec;
            if (units.IsMember(index))
                drawn = ReaimPlaybackResolver.Shared.ResolveForFrame(
                    unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments), rec, plan, unit.ReaimSchedule.Value, launch, out _);
            if (ReferenceEquals(drawn, rec) && plan.SubstitutesPieces && unit.LaterPieceTransferSegments != null)
                drawn = ReaimPlaybackResolver.Shared.ResolvePieceForFrame(
                    unit.ResolveReaimMemberKey(unit.LaterPieceTransferRecordingId, unit.LaterPieceTransferSegments),
                    unit.LaterPieceTransferSegments, rec, plan, unit.ReaimSchedule.Value, launch, out _);
            if (ReferenceEquals(drawn, rec) && GhostPlaybackLogic.TryGetPassedMoonAim(unit, launch, out IMoonWindowAim aim, out double turnDeg))
                drawn = GhostPlaybackLogic.LetGoBesideItsShip(unit, index, rec, aim, turnDeg);
            return ofTheWindow[index] = drawn;
        }

        private readonly Dictionary<int, IPlaybackTrajectory> ofTheWindow = new Dictionary<int, IPlaybackTrajectory>();

        // An orbit turned as a whole comes out of the turn with other last digits (AxisTurn.TurnElements): at an inclination of a
        // tenth of a degree some 1e-11 degrees off. Which digits hangs on the angle, so held to the digit a launch would be told now
        // on the recorded orbit and now on one of its own, and another launch than the one that was shared.
        private const double RoundingDegrees = 1e-9;

        // An orbit that is the recorded one turned about the axis is that one with a turn.
        internal static bool TryRecordedTurned(Recording rec, in OrbitSegment on, double at, out OrbitSegment recorded, out double degrees)
        {
            Recording flown = rec.Flown;
            recorded = default(OrbitSegment);
            degrees = 0.0;
            if (at > flown.EndUT + SameSeconds)
                return false;
            if (Among(flown.OrbitSegments, on, at, ref recorded, ref degrees))
                return true;
            foreach (TrackSection section in flown.TrackSections)
                if (Among(section.checkpoints, on, at, ref recorded, ref degrees))
                    return true;
            return false;
        }

        private static bool Among(List<OrbitSegment> orbits, OrbitSegment on, double at, ref OrbitSegment recorded, ref double degrees)
        {
            for (int i = 0; orbits != null && i < orbits.Count; i++)
            {
                OrbitSegment o = orbits[i];
                double lan = on.longitudeOfAscendingNode;
                if (at < o.startUT - EdgeSeconds || at > o.endUT + EdgeSeconds)
                    continue;
                OrbitSegment turnedBack = on;
                turnedBack.longitudeOfAscendingNode = o.longitudeOfAscendingNode;
                if (Math.Abs(on.inclination - o.inclination) <= RoundingDegrees && Math.Abs(Math.IEEERemainder(on.argumentOfPeriapsis - o.argumentOfPeriapsis, 360.0)) <= RoundingDegrees)
                {
                    turnedBack.inclination = o.inclination;
                    turnedBack.argumentOfPeriapsis = o.argumentOfPeriapsis;
                }
                if (!IsSameOrbit(o, turnedBack))
                    continue;
                recorded = o;
                degrees = lan - o.longitudeOfAscendingNode;
                return true;
            }
            return false;
        }

        private bool TrySampleUT(int index, Recording rec, double ut, out double at)
        {
            long cycle;
            if (!GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out at, out cycle) || cycle != launch)
                return false;
            if (units.IsMember(index))
            {
                // A ship that waits where two of its recordings meet is drawn by the later one alone.
                bool isTakenOver = GhostPlaybackLogic.IsTakenOverAtItsEnd(unit, index, ut, at, rows, GhostPlaybackLogic.SceneStationApproachLiveQuery,
                    isDrawnNow: false, isSkipped: null, isDrawn: null);
                at = GhostPlaybackLogic.ResolveTrackingStationSampleUT(index, rec.StartUT, rec.EndUT, ut, units, out bool hidden);
                return !hidden && !isTakenOver;
            }
            // A stage dropped between two planets of a tour falls for as long as the launch lets it.
            return Decide(unit.DrawsEachLaunch ? OfTheWindow(index, rec) : rec, ut, out at, out _)
                == GhostPlaybackLogic.UnitMemberRenderDecision.Render;
        }

        /// <summary>
        /// Which of a recording's surfaces the scenes read at a recorded date, in their order
        /// (<c>ParsekFlightGhostPositioner.TryResolvePlaybackWorldPosition</c>), and how far that surface is turned back.
        /// </summary>
        /// <param name="isBeside">It is recorded beside another ship. <paramref name="shift"/> is that of its own path then, and
        /// <see cref="anchoredShift"/> the one it has beside the recorded ship.</param>
        private string WhereItIsRead(IPlaybackTrajectory drawn, double at, in LoopTurnBack turn, int index,
            out OrbitSegment? on, out string body, out BodyFixedTurn shift, out bool isBeside)
        {
            isBeside = false;
            on = null;
            body = null;
            shift = default(BodyFixedTurn);
            OrbitSegment orbit;
            if (GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment(drawn, at, out orbit, out _))
                return ReadOnOrbit(drawn, orbit, at, turn, out on, out body, out shift);
            int s = drawn.TrackSections == null ? -1 : GhostPlaybackEngine.DrawnSectionIndex(drawn, at, turn.ShadowSections);
            if (s >= 0)
            {
                TrackSection section = drawn.TrackSections[s];
                List<TrajectoryPoint> samples = section.referenceFrame == ReferenceFrame.Relative ? section.bodyFixedFrames : section.frames;
                body = samples != null && samples.Count > 0 ? samples[0].bodyName : null;
                if (section.referenceFrame == ReferenceFrame.Relative)
                {
                    shift = turn.AnchoredBodyFixedShiftFor(GhostPlaybackLogic.TurnBackAnchorKey(section), body);
                    // A dropped stage has the ship it fell from.
                    if (drawn.ParentAnchorRecordingId != null)
                        return null;
                    if (!IsBesideAKnownShip(section, rows[index]))
                        return BesideAnother;
                    anchoredShift = shift;
                    shift = turn.BodyFixedShiftFor(body);
                    isBeside = true;
                    return null;
                }
                if (body != null)
                {
                    if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint && TryFindOrbit(section.checkpoints, at, out orbit))
                    {
                        on = orbit;
                        body = orbit.bodyName;
                        // Handed out turned already.
                        if (turn.TurnedConicBodies.Covers(body))
                        {
                            shift = turn.ReplayOffsetSeconds;
                            return null;
                        }
                    }
                    shift = turn.BodyFixedShiftFor(body);
                    return null;
                }
            }
            if (CoastBridgePlayback.TryGetBridgeAtUT(drawn, at, out orbit, out _)
                || (!TrajectoryMath.IsSurfaceAtUT(drawn.TrackSections, at) && TryFindOrbit(drawn.OrbitSegments, at, out orbit)))
                return ReadOnOrbit(drawn, orbit, at, turn, out on, out body, out shift);
            if (drawn.Points != null && drawn.Points.Count > 0)
            {
                body = drawn.Points[0].bodyName;
                foreach (TrajectoryPoint point in drawn.Points)
                {
                    betweenBodies = point.ut > at && point.bodyName != body;
                    if (point.ut > at)
                        break;
                    body = point.bodyName;
                }
                shift = turn.BodyFixedShiftFor(body);
            }
            else if (drawn is ReaimedTrajectory window && window.TryFindLandingTurnSection(at, out s))
            {
                body = window.Inner.TrackSections[s].frames[0].bodyName;
                shift = turn.ShiftFor(body, turn.KnobShiftSeconds);
            }
            else if (drawn.SurfacePos.HasValue)
                body = drawn.SurfacePos.Value.body;
            return null;
        }

        private static string ReadCircling(IPlaybackTrajectory drawn, LoopCircling circling, double at, in LoopTurnBack turn,
            out OrbitSegment? on, out string body, out BodyFixedTurn shift)
        {
            string why = ReadOnOrbit(drawn, circling.Orbit, at, turn, out on, out body, out shift);
            // On a tour the orbit is where it is flown already.
            if (circling.InSpace)
                shift = turn.ReplayOffsetSeconds;
            return why;
        }

        private static string ReadOnOrbit(IPlaybackTrajectory drawn, in OrbitSegment orbit, double at, in LoopTurnBack turn,
            out OrbitSegment? on, out string body, out BodyFixedTurn shift)
        {
            on = orbit;
            body = orbit.bodyName;
            LoopPathTurn path = turn.ConicTurn(orbit);
            double seconds = GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                drawn, orbit, true, at, at + turn.ReplayOffsetSeconds, turn.KnobShiftSeconds, path);
            shift = seconds == 0.0 && path != null && turn.IsActive ? turn.BodyFixedShiftFor(body) : new BodyFixedTurn(seconds + turn.ReplayOffsetSeconds);
            return null;
        }

        private static bool TryFindOrbit(List<OrbitSegment> orbits, double at, out OrbitSegment orbit)
        {
            OrbitSegment? found = TrajectoryMath.FindOrbitSegment(orbits, at);
            orbit = found ?? default(OrbitSegment);
            return found.HasValue;
        }

        private static bool IsRecorded(Recording rec, OrbitSegment on, double at)
        {
            Recording flown = rec.Flown;
            return at <= flown.EndUT + SameSeconds && (Holds(flown.OrbitSegments) || flown.TrackSections.Exists(s => Holds(s.checkpoints))
                || CoastBridgePlayback.TryGetBridgeAtUT(flown, at, out _, out _));

            bool Holds(List<OrbitSegment> orbits)
                => orbits != null && orbits.Exists(o => IsSameOrbit(o, on) && at >= o.startUT - EdgeSeconds && at <= o.endUT + EdgeSeconds);
        }

        // ------------------------------------------------------------------ the stretches

        /// <summary>
        /// More laps on a closed orbit are the recorded lap again and again on the clock; the ship flies on round the
        /// same orbit, so they are one part with the date running on.
        /// </summary>
        private void JoinLaps(List<ShownPart> parts)
        {
            for (int i = 0; i + 1 < parts.Count;)
            {
                ShownPart a = parts[i], b = parts[i + 1];
                double apart = (b.FromUT - RecordedAtStart(b)) - (a.FromUT - RecordedAtStart(a));
                double lap = a.From.On.HasValue ? LapSeconds(a.From.On.Value) : double.NaN;
                if (a.Stands || b.Stands || !b.From.On.HasValue || !a.From.On.HasValue || !IsSameOrbit(a.From.On.Value, b.From.On.Value)
                    || b.FromUT - a.UntilUT > EdgeSeconds || !IsSameTurn(a.From.TurnDegrees, b.From.TurnDegrees) || !(lap > 0.0)
                    || Math.Abs(apart) < SameSeconds || Math.Abs(Math.IEEERemainder(apart, lap)) > SameSeconds)
                {
                    i++;
                    continue;
                }
                a.UntilUT = b.UntilUT;
                a.From.OnItsOwn = true;
                parts[i] = a;
                parts.RemoveAt(i + 1);
            }
        }

        private double LapSeconds(in OrbitSegment orbit)
            => orbit.semiMajorAxis > 0.0 && orbit.eccentricity < 1.0
                ? 2.0 * Math.PI * Math.Sqrt(orbit.semiMajorAxis * orbit.semiMajorAxis * orbit.semiMajorAxis / bodies.GravParameter(orbit.bodyName))
                : double.NaN;

        private static double RecordedAtStart(in ShownPart part) => part.Stands ? part.From.RecordedUT : part.From.RecordedUT - (part.From.UT - part.FromUT);

        private static void AddTo(List<LaunchStretch> stretches, in ShownPart part)
        {
            var next = new LaunchStretch
            {
                GameUT = part.FromUT, Seconds = part.UntilUT - part.FromUT, RecordedUT = RecordedAtStart(part), Stands = part.Stands,
                InSpace = part.How == Going.InSpace, TurnDegrees = part.How == Going.WithTheGround ? part.From.TurnDegrees - (part.From.UT - part.FromUT) * part.From.DegreesPerSecond : part.From.TurnDegrees,
                // It hangs where one orbit goes over into the next, and a date there is read on either: which one is said.
                Body = part.From.Body, Tilt = part.From.Tilt,
                Orbit = part.From.OnItsOwn || part.How == Going.InSpace || part.From.AtStation != null ? part.From.On : null, AtStation = part.From.AtStation,
            };
            int last = stretches.Count - 1;
            if (last >= 0 && GoesOn(stretches[last], next))
            {
                LaunchStretch longer = stretches[last];
                longer.Seconds = next.UntilUT - longer.GameUT;
                stretches[last] = longer;
                return;
            }
            stretches.Add(next);
        }

        private static bool GoesOn(in LaunchStretch a, in LaunchStretch b)
            => a.AtStation == b.AtStation && a.Body == b.Body && LaunchStretch.IsSameTilt(a.Tilt, b.Tilt) && a.Stands == b.Stands && a.InSpace == b.InSpace && (!a.Stands || a.InSpace)
                && b.GameUT - a.UntilUT < EdgeSeconds && Math.Abs(a.RecordedAt(b.GameUT) - b.RecordedUT) < SameSeconds && IsSameTurn(a.TurnDegrees, b.TurnDegrees)
                && (a.Orbit.HasValue ? b.Orbit.HasValue && IsSameOrbit(a.Orbit.Value, b.Orbit.Value) : !b.Orbit.HasValue);
    }
}
