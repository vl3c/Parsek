using System;
using System.Collections.Generic;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // A ship that circled low round its planet before it flew on may leave that orbit at any point of the
    // lap (owner ruling 2026-12-24; rules file section 6): it goes on round it for a part of a lap, and all
    // it flies afterwards is turned about the planet's axis by as much. That holds for a round, level orbit
    // alone: there every point of the lap is the recorded one, turned.
    //
    // The wait stands at the end of the recorded coast on that orbit. It is flown on the circle through the
    // place the ship has there and that place turned, both at one height: a hair off the recorded orbit, so
    // the ship neither jumps in nor out of it. A part of a lap that would take the ship out of its plane, or
    // needs another speed, is refused. Frame: the stored element frame (z = the planet's axis). Pure.
    internal sealed class LowOrbitWait
    {
        /// <summary>The most a round orbit is stretched, and a level one is tilted (degrees).</summary>
        internal const double RoundEccentricity = 0.02;
        internal const double LevelDegrees = 2.0;

        /// <summary>The most the circle's speed may be off the ship's own at either end, as a share of it.</summary>
        internal const double MaxSpeedStep = 0.05;

        // The same for a wait that joins its two places (JoinsItsPlaces): the course may bend there by as much as a ship may
        // come down off its recorded one (LandingWait.MaxTurnDegrees).
        private static readonly double MostSpeedStepWhereItJoins = 2.0 * Math.Sin(0.5 * LandingWait.MaxTurnDegrees * Math.PI / 180.0);

        // Two pieces of one orbit are of one size, but for this share of it.
        private const double SameOrbitShare = 0.005;
        // An orbit cut off by a change of warp goes on in the next piece this soon.
        private const double SameInstantSeconds = 1e-3;
        private const double SettledRadians = 1e-13;
        private const int Steps = 40;
        private const double TwoPi = 2.0 * Math.PI;

        private readonly Vector3d place;
        private readonly Vector3d velocity;
        private readonly Vector3d normal;
        private readonly double gravParameter;

        /// <summary>The recorded instant the ship waits at: from here on its path is turned.</summary>
        public double LeaveUT { get; }
        public string BodyName { get; }
        public uint Ship { get; }

        /// <summary>How far another ship may be off the orbit it was left on and still go on round it alone.</summary>
        internal double MaxGapMeters => LandingWait.MaxGapShare * place.magnitude;

        /// <summary>How fast the ship goes round the planet's axis on the circle (radians per second, signed).</summary>
        public double Rate { get; }

        /// <summary>How fast the circle is read while the ship waits, as a share of its own speed: 1 for a ship on its
        /// own, and what keeps one that waits docked beside its station (<see cref="Rate"/>).</summary>
        public double ReadShare { get; }

        // lapSeconds: of the station it waits docked at; NaN for a ship on its own. The circle through one place of an
        // orbit has another lap than that orbit, however round it is, and a wait of many laps adds that up.
        private LowOrbitWait(uint ship, string bodyName, double leaveUT, double gravParameter, Vector3d place, Vector3d velocity,
            double lapSeconds)
        {
            Ship = ship;
            BodyName = bodyName;
            LeaveUT = leaveUT;
            this.gravParameter = gravParameter;
            this.place = place;
            this.velocity = velocity;
            normal = Vector3d.Cross(place, velocity).normalized;
            double radius = place.magnitude;
            double circles = Math.Sqrt(gravParameter / (radius * radius * radius));
            ReadShare = lapSeconds > 0.0 ? TwoPi / lapSeconds / circles : 1.0;
            Rate = circles * ReadShare * Math.Sign(normal.z);
        }

        /// <summary>
        /// The last low orbit <paramref name="ship"/> flew round <paramref name="planet"/> between
        /// <paramref name="fromUT"/> and <paramref name="beforeUT"/>, or the <paramref name="first"/> one (a ship may
        /// go round again near a high station, where a lap takes hours), over what <paramref name="pieces"/> draw of
        /// it: the wait is at its recorded end. Null with <paramref name="reason"/> when it flew none that is round
        /// and level. Pure.
        /// </summary>
        internal static LowOrbitWait TryFind(
            IReadOnlyList<MoonTrip.Piece> pieces, uint ship, in TrajectoryMath.BoundaryFrame.BodyRotation planet,
            double beforeUT, out string reason, double fromUT = double.NegativeInfinity, bool first = false)
        {
            reason = "no low orbit was flown";
            if (first)
                beforeUT = Math.Min(beforeUT, FirstOrbitEndsBefore(pieces, ship, planet.BodyName));
            if (!TryFindLast(pieces, ship, planet.BodyName, fromUT, beforeUT, o => IsRound(o) && IsLevel(o), out OrbitSegment last))
                return null;
            LowOrbitWait wait = AtTheEndOf(last, ship, planet.GravParameter);
            reason = wait == null ? "the low orbit does not propagate" : null;
            return wait;
        }

        // The last recorded orbit of the ship round the body in that time that `fits`, cut where the piece is.
        private static bool TryFindLast(
            IReadOnlyList<MoonTrip.Piece> pieces, uint ship, string bodyName, double fromUT, double beforeUT,
            Func<OrbitSegment, bool> fits, out OrbitSegment last)
        {
            last = default;
            bool found = false;
            for (int i = 0; pieces != null && i < pieces.Count; i++)
            {
                Recording rec = pieces[i].Recording;
                for (int s = 0; rec?.OrbitSegments != null && rec.VesselPersistentId == ship && s < rec.OrbitSegments.Count; s++)
                {
                    OrbitSegment at = rec.OrbitSegments[s];
                    double endUT = Math.Min(at.endUT, pieces[i].ToUT);
                    if (at.isPredicted || !fits(at)
                        || !string.Equals(at.bodyName, bodyName, StringComparison.Ordinal)
                        || !(endUT > Math.Max(at.startUT, pieces[i].FromUT)) || !(endUT < beforeUT) || !(at.startUT >= fromUT)
                        || (found && !(endUT > last.endUT)))
                        continue;
                    last = at;
                    last.endUT = endUT;
                    found = true;
                }
            }
            return found;
        }

        /// <summary>
        /// The wait for the ground of <paramref name="body"/> in the last orbit <paramref name="ship"/> flew there in that
        /// time: any point of a round, level one; from a tilted, or else a stretched, one that <paramref name="isClear"/> of the
        /// ground all the way round the ship leaves at the recorded place alone, once the ground is back under it. Null with
        /// <paramref name="reason"/> when it flew neither. Pure.
        /// </summary>
        internal static LowOrbitWait TryFindOverGround(
            IReadOnlyList<MoonTrip.Piece> pieces, uint ship, in TrajectoryMath.BoundaryFrame.BodyRotation body,
            double fromUT, double beforeUT, Func<OrbitSegment, bool> isClear, out string reason)
        {
            LowOrbitWait wait = TryFind(pieces, ship, body, beforeUT, out reason, fromUT);
            if (wait != null || !(TryFindLast(pieces, ship, body.BodyName, fromUT, beforeUT, o => IsRound(o) && isClear(o), out OrbitSegment last)
                    || TryFindLast(pieces, ship, body.BodyName, fromUT, beforeUT, isClear, out last)))
                return wait;
            return InWholeLapsOverGround(last, ship, body, out reason);
        }

        /// <summary>
        /// The wait for the ground of <paramref name="body"/> in the last round but tilted orbit <paramref name="ship"/> flew
        /// there in that time, for a ship that goes on far: once the ground is back under the recorded place, within the limits
        /// of <see cref="LandingWait"/>, it goes round on the circle through that place and the one it has turned to, and so
        /// leaves without a step. Null when it flew none that <paramref name="isClear"/> of the ground, and for one it leaves on too
        /// steep a course: both places lie equally far from the equator, so the circle through them bends the course by at least its
        /// angle with the equator at one of the two. Pure.
        /// </summary>
        internal static LowOrbitWait TryFindTilted(
            IReadOnlyList<MoonTrip.Piece> pieces, uint ship, in TrajectoryMath.BoundaryFrame.BodyRotation body,
            double fromUT, double beforeUT, Func<OrbitSegment, bool> isClear)
        {
            LowOrbitWait wait = TryFindLast(pieces, ship, body.BodyName, fromUT, beforeUT, o => IsRound(o) && !IsLevel(o) && isClear(o), out OrbitSegment last)
                ? InWholeLapsOverGround(last, ship, body, out _) : null;
            if (wait == null)
                return null;
            wait.JoinsItsPlaces = true;
            Vector3d east = new Vector3d(-wait.place.y, wait.place.x, 0.0).normalized;
            double alongTheEquator = Math.Min(1.0, Math.Abs(Vector3d.Dot(wait.velocity.normalized, east)));
            return 2.0 * Math.Sin(0.5 * Math.Acos(alongTheEquator)) <= MostSpeedStepWhereItJoins + 1e-9 ? wait : null;
        }

        private static LowOrbitWait InWholeLapsOverGround(
            in OrbitSegment orbit, uint ship, in TrajectoryMath.BoundaryFrame.BodyRotation body, out string reason)
        {
            LandingWait passes = LandingWait.TryBuild(orbit, body.GravParameter, body.RotationPeriod, out reason);
            LowOrbitWait wait = passes == null ? null : InWholeLaps(orbit, ship, body.GravParameter);
            if (wait != null)
                wait.passes = passes;
            return wait;
        }

        /// <summary>The same wait at the end of <paramref name="orbit"/>, flown by <paramref name="ship"/>. Null with
        /// <paramref name="reason"/> when it does not come over that ground again. Pure.</summary>
        internal static LowOrbitWait OverGroundAtTheEndOf(
            in OrbitSegment orbit, uint ship, in TrajectoryMath.BoundaryFrame.BodyRotation body, out string reason)
        {
            reason = "the orbit does not propagate";
            return IsRound(orbit) && IsLevel(orbit) ? AtTheEndOf(orbit, ship, body.GravParameter)
                : InWholeLapsOverGround(orbit, ship, body, out reason);
        }

        /// <summary>The wait at the end of <paramref name="orbit"/>, a round and level one, alone or docked at a
        /// station of <paramref name="lapSeconds"/>. Null when it does not propagate. Pure.</summary>
        internal static LowOrbitWait AtTheEndOf(
            in OrbitSegment orbit, uint ship, double gravParameter, double lapSeconds = double.NaN)
        {
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, gravParameter, out TwoBodyOrbit flown))
                return null;
            flown.GetStateAtUT(orbit.endUT, out Vector3d position, out Vector3d speed);
            return new LowOrbitWait(ship, orbit.bodyName, orbit.endUT, gravParameter, position, speed, lapSeconds);
        }

        // The start of the first orbit that is another one than the ship's first round, level one: a change of warp
        // cuts one orbit into pieces.
        private static double FirstOrbitEndsBefore(IReadOnlyList<MoonTrip.Piece> pieces, uint ship, string planet)
        {
            var flown = new List<OrbitSegment>();
            for (int i = 0; i < (pieces?.Count ?? 0); i++)
                if (pieces[i].Recording?.OrbitSegments != null && pieces[i].Recording.VesselPersistentId == ship)
                    foreach (OrbitSegment at in pieces[i].Recording.OrbitSegments)
                        if (!at.isPredicted && at.endUT > pieces[i].FromUT && at.startUT < pieces[i].ToUT)
                            flown.Add(at);
            flown.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            int first = flown.FindIndex(s => IsRound(s) && IsLevel(s) && string.Equals(s.bodyName, planet, StringComparison.Ordinal));
            for (int i = first + 1; first >= 0 && i < flown.Count; i++)
                if (flown[i].bodyName != planet || !IsRound(flown[i]) || !IsLevel(flown[i])
                    || Math.Abs(flown[i].semiMajorAxis - flown[first].semiMajorAxis) > SameOrbitShare * flown[first].semiMajorAxis)
                    return flown[i].startUT + SameInstantSeconds;
            return double.PositiveInfinity;
        }

        /// <summary>Round enough that every point of the lap is any other one, turned; <paramref name="pushedShare"/>: how far off its
        /// recorded orbit a push may have brought it, both ways together, as a share of its distance. Pure.</summary>
        internal static bool IsRound(in OrbitSegment orbit, double pushedShare = 0.0)
            => orbit.semiMajorAxis > 0.0 && orbit.eccentricity <= RoundEccentricity + pushedShare / 4.0;

        /// <summary>Level enough to be turned about the planet's own axis. Pure.</summary>
        internal static bool IsLevel(in OrbitSegment orbit, double pushedShare = 0.0)
            => Math.Abs(Math.Sin(orbit.inclination * Math.PI / 180.0)) <= Math.Sin(LevelDegrees * Math.PI / 180.0) + pushedShare / 2.0;

        /// <summary>
        /// The shortest wait after which the ship leaves <paramref name="turnAtZeroRadians"/> further round
        /// than recorded, where every second of the wait asks for <paramref name="turnRate"/> more of it.
        /// Between 0 and one lap, seen from what turns at that rate. Pure.
        /// </summary>
        internal double SecondsFor(double turnAtZeroRadians, double turnRate) => SecondsFor(turnAtZeroRadians, turnRate, 0);

        // The same with so many laps more.
        private double SecondsFor(double turnAtZeroRadians, double turnRate, int moreLaps)
        {
            double rate = Rate - turnRate;
            double ahead = turnAtZeroRadians * Math.Sign(rate) % TwoPi;
            if (ahead < 0.0)
                ahead += TwoPi;
            ahead += moreLaps * TwoPi;
            return Settled(turnAtZeroRadians, turnRate, ahead / Math.Abs(rate));
        }

        // The wait near `seconds` whose circle brings the ship to its turned place.
        private double Settled(double turnAtZeroRadians, double turnRate, double seconds)
        {
            double rate = Rate - turnRate;
            // The way over the pole side of a tilted lap is not quite the way round the axis: settle on it.
            // What asks may turn faster than the ship goes round, and then a longer wait falls behind.
            double gained = rate * Math.Sign(Rate);
            for (int i = 0; i < Steps; i++)
            {
                double off = ArcRadians(turnAtZeroRadians + turnRate * seconds, seconds) - Math.Abs(Rate) * seconds;
                seconds += off / gained;
                if (Math.Abs(off) <= SettledRadians)
                    break;
            }
            return Math.Max(0.0, seconds);
        }

        /// <summary>How far round the ship leaves the orbit after a wait of <paramref name="seconds"/>, seen from
        /// its recorded place there (radians about the planet's axis): the other way round of
        /// <see cref="SecondsFor"/>. Pure.</summary>
        internal double TurnAfter(double seconds)
        {
            double turn = Rate * seconds;
            for (int i = 0; i < Steps; i++)
            {
                double off = ArcRadians(turn, seconds) - Math.Abs(Rate) * seconds;
                turn -= off * Math.Sign(Rate);
                if (Math.Abs(off) <= SettledRadians)
                    break;
            }
            return turn;
        }

        // How far along the circle the ship flies in the wait to its place turned by `turn`, whole laps with
        // it. The laps are those of the axis angle the wait covers.
        private double ArcRadians(double turn, double seconds)
        {
            double around = turn * Math.Sign(Rate);
            double expected = Math.Abs(Rate) * seconds;
            around += TwoPi * Math.Round((expected - around) / TwoPi);
            double part = around - TwoPi * Math.Floor(around / TwoPi);
            Vector3d there = Turned(place, turn);
            double arc = Math.Atan2(Vector3d.Cross(place, there).magnitude, Vector3d.Dot(place, there));
            return around - part + (part > Math.PI ? TwoPi - arc : arc);
        }

        /// <summary>
        /// The shortest wait of <see cref="SecondsFor(double, double)"/> that a circle near the recorded orbit flies. About half a
        /// lap round the axis a tilted orbit has no such circle; what the wait asks for changes with every lap, so the
        /// ship then goes round a few times more. <paramref name="wait"/> is null when it need not wait. Pure.
        /// </summary>
        internal bool TryWaitOutTurn(double turnAtZeroRadians, double turnRate, double leastSeconds, out double turnRadians, out LadderCircling wait)
        {
            wait = null;
            turnRadians = turnAtZeroRadians;
            int most = MostMoreLaps(turnRate);
            for (int more = 0; more <= most; more++)
            {
                double seconds = SecondsFor(turnAtZeroRadians, turnRate, more);
                turnRadians = turnAtZeroRadians + turnRate * seconds;
                if (seconds < leastSeconds || TryMake(seconds, turnRadians, out wait))
                    return true;
            }
            return false;
        }

        /// <summary>The longest wait <see cref="TryWaitOutTurn"/> gives. Without a bound near the height at which the ship
        /// stands above one place. Pure.</summary>
        internal double MostSeconds(double turnRate)
            => ((MostMoreLaps(turnRate) + 1) * TwoPi + 4.0 * Tilt) / Math.Abs(Rate - turnRate);

        /// <summary>A lap of the circle, seconds.</summary>
        internal double LapSeconds => recorded.HasValue
            ? TwoPi * Math.Sqrt(recorded.Value.semiMajorAxis * recorded.Value.semiMajorAxis * recorded.Value.semiMajorAxis / gravParameter)
            : TwoPi / Math.Abs(Rate);

        /// <summary>True for a stretched or tilted orbit, which the ship leaves at the recorded place alone.</summary>
        internal bool WholeLaps => recorded.HasValue;

        /// <summary>True for a wait it leaves beside the recorded place, not on it: the ground is only near under it then
        /// (<see cref="LandingWait.MaxGapMeters"/>).</summary>
        internal bool LeavesBesideItsPlace => passes != null && !JoinsItsPlaces;

        /// <summary>True for one of <see cref="TryFindTilted"/>.</summary>
        internal bool JoinsItsPlaces { get; private set; }

        // The orbit it goes round then, and how the recorded place there comes back over the turning ground; null for a
        // wait that no ground asks for.
        private OrbitSegment? recorded;
        private LandingWait passes;

        /// <summary>The wait of whole laps at the end of <paramref name="orbit"/>, whatever its shape. Null when it does not
        /// propagate. Pure.</summary>
        internal static LowOrbitWait InWholeLaps(in OrbitSegment orbit, uint ship, double gravParameter)
        {
            LowOrbitWait wait = AtTheEndOf(orbit, ship, gravParameter);
            if (wait != null)
                wait.recorded = orbit;
            return wait;
        }

        /// <summary>How long a ship may have to go round before the ground, which turns by <paramref name="turnRate"/>, fits:
        /// one lap over it from a round, level orbit, and never more turns of it than are looked through. An orbit that all but
        /// stands over one place would take years. Pure.</summary>
        internal double LongestOverGround(double turnRate)
            => passes?.LongestSeconds
                ?? Math.Min(TwoPi / Math.Abs(Rate - turnRate), LandingWait.TurnsLookedThrough * TwoPi / Math.Abs(turnRate));

        /// <summary>
        /// The wait after which the ship leaves <paramref name="turnAtZeroRadians"/> further round than recorded, where
        /// every second of it asks for <paramref name="turnRate"/> more; null when it need not wait. False when no lap
        /// brings it there. Pure.
        /// </summary>
        internal bool TryWaitForGround(double turnAtZeroRadians, double turnRate, double leastSeconds, out LadderCircling wait)
        {
            wait = null;
            double seconds;
            if (JoinsItsPlaces)
                return TryJoinPlaces(turnAtZeroRadians, turnRate, leastSeconds, out wait);
            if (passes == null)
            {
                seconds = SecondsFor(turnAtZeroRadians, turnRate);
                if (seconds > LandingWait.TurnsLookedThrough * TwoPi / Math.Abs(turnRate))
                    return false;
            }
            else if (!passes.TryRead(turnAtZeroRadians / turnRate, out seconds, out _))
                return false;
            return !(seconds > leastSeconds) || TryMake(seconds, turnAtZeroRadians + turnRate * seconds, out wait);
        }

        // The first pass whose circle keeps the ship near its course: a steep orbit has one only where the ship left it near its
        // highest or lowest place.
        private bool TryJoinPlaces(double turnAtZeroRadians, double turnRate, double leastSeconds, out LadderCircling wait)
        {
            wait = null;
            double pass = 0.0;
            for (double least = 0.0; passes.TryRead(turnAtZeroRadians / turnRate, least, out pass, out _); least = pass + 0.5 * passes.BetweenPasses)
            {
                if (pass <= leastSeconds)
                    return true;
                double seconds = Settled(turnAtZeroRadians, turnRate, pass);
                if (TryMake(seconds, turnAtZeroRadians + turnRate * seconds, out wait))
                    return true;
            }
            return false;
        }

        /// <summary>So many laps of the recorded orbit, for a wait in whole laps. Pure.</summary>
        internal LadderCircling Laps(int laps)
        {
            OrbitSegment round = recorded.Value;
            round.startUT = LeaveUT;
            round.endUT = LeaveUT + laps * LapSeconds;
            return new LadderCircling(LeaveUT, laps, LapSeconds, 0.0, round);
        }

        /// <summary>
        /// The fewest laps of which one always ends with the ground within half of <paramref name="gapDeg"/> of any place it is
        /// asked for, where it turns by <paramref name="degPerLap"/> in each; -1 when <paramref name="most"/> are not enough. Pure.
        /// </summary>
        internal static int LapsForEveryPlace(double degPerLap, double gapDeg, int most)
        {
            var stands = new List<double>();
            for (int laps = 0; laps <= most; laps++)
            {
                double at = laps * degPerLap % 360.0;
                stands.Add(at < 0.0 ? at + 360.0 : at);
                stands.Sort();
                double widest = stands[0] + 360.0 - stands[laps];
                for (int i = 1; i <= laps; i++)
                    widest = Math.Max(widest, stands[i] - stands[i - 1]);
                if (widest <= gapDeg)
                    return laps;
            }
            return -1;
        }

        /// <summary>A turn this near half a turn, on either side, has no circle near a tilted orbit
        /// (<see cref="TryMake"/>).</summary>
        internal double RefusedRadians
        {
            get
            {
                double speedStep = (velocity - Vector3d.Cross(normal, place).normalized * Math.Sqrt(gravParameter / place.magnitude)).magnitude
                    / velocity.magnitude;
                double left = Math.Sqrt(Math.Max(0.0, MaxSpeedStep * MaxSpeedStep - speedStep * speedStep));
                return 2.0 * Math.Asin(Math.Min(1.0, Tilt / left));
            }
        }

        private double Tilt => Math.Acos(Math.Min(1.0, Math.Abs(normal.z)));

        // Turned by t, a plane tilted by i stands 2 i sin(t/2) off itself, and the circle through both places leaves the
        // recorded path at i / cos(t/2) at the most: too much within RefusedRadians of half a turn. Each lap more moves the
        // turn on by what the ground turns in it.
        private int MostMoreLaps(double turnRate)
        {
            double perLap = TwoPi * Math.Abs(turnRate / (Rate - turnRate));
            double laps = Math.Ceiling(2.0 * RefusedRadians / perLap);
            return laps < int.MaxValue ? (int)laps : int.MaxValue - 1;
        }

        /// <summary>
        /// The wait of <paramref name="seconds"/> that takes the ship to its place turned by
        /// <paramref name="turnRadians"/>. False when no circle near the recorded orbit does. Pure.
        /// </summary>
        internal bool TryMake(double seconds, double turnRadians, out LadderCircling wait)
        {
            wait = null;
            if (!(seconds > 0.0) || double.IsInfinity(seconds) || double.IsNaN(turnRadians))
                return false;
            if (passes != null && !JoinsItsPlaces)
            {
                OrbitSegment round = recorded.Value;
                round.startUT = LeaveUT;
                round.endUT = LeaveUT + seconds;
                wait = new LadderCircling(LeaveUT, 1, seconds, 0.0, round);
                return true;
            }
            double turn = turnRadians % TwoPi;
            Vector3d there = Turned(place, turn);
            Vector3d axis = AxisThrough(there);
            double speed = Math.Sqrt(gravParameter / place.magnitude);
            return TryFly(seconds, turn, Vector3d.Cross(axis, place).normalized * speed, Vector3d.Cross(axis, there).normalized * speed, out wait);
        }

        /// <summary>
        /// The same for a ship that waits as long as a station does that goes round at <paramref name="meanRate"/> (radians per
        /// second, unsigned): on a stretched orbit it takes another time for a lap than a circle through the ship's place, a lap
        /// more or less after some 60 of them at 1%. The orbit is the one that starts at the place and is at the turned one in that time,
        /// its low point half way between them. Not <paramref name="exact"/> where there is none near the recorded one, about half a
        /// lap past a few whole ones: the wait is then the circle. Pure.
        /// </summary>
        internal bool TryMakeBeside(double seconds, double turnRadians, double meanRate, out LadderCircling wait, out bool exact)
        {
            exact = true;
            if (!TryMake(seconds, turnRadians, out wait) || passes != null)
                return wait != null;
            double turn = turnRadians % TwoPi;
            Vector3d there = Turned(place, turn);
            Vector3d axis = AxisThrough(there);
            double swept = Math.Atan2(Vector3d.Dot(axis, Vector3d.Cross(place, there)), Vector3d.Dot(place, there));
            swept += TwoPi * Math.Round((meanRate * seconds - swept) / TwoPi);
            exact = false;
            if (!(swept > 0.0) || !TryStretch(swept, seconds, out double e))
                return true;
            double half = 0.5 * swept, side = Math.Sqrt(gravParameter / (place.magnitude * (1.0 + e * Math.Cos(half))));
            double up = side * e * Math.Sin(half), along = side * (1.0 + e * Math.Cos(half));
            if (TryFly(seconds, turn, place.normalized * -up + Vector3d.Cross(axis, place).normalized * along,
                    there.normalized * up + Vector3d.Cross(axis, there).normalized * along, out LadderCircling beside))
            {
                wait = beside;
                exact = true;
            }
            return true;
        }

        /// <summary>The wait of so many whole laps beside a station that takes <paramref name="seconds"/> for them: the orbit goes through the
        /// ship's place the way it went there, with a lap as long as the station's. Pure.</summary>
        internal bool TryMakeLaps(long laps, double seconds, out LadderCircling wait)
        {
            double lap = seconds / laps, a = Math.Pow(gravParameter * lap * lap / (TwoPi * TwoPi), 1.0 / 3.0);
            Vector3d leaves = velocity.normalized * Math.Sqrt(gravParameter * (2.0 / place.magnitude - 1.0 / a));
            if (!TryFly(seconds, 0.0, leaves, leaves, out wait))
                return false;
            wait = new LadderCircling(wait.AtUT, laps, lap, wait.DeltaV, wait.Orbit);
            return true;
        }

        /// <summary>
        /// The wait beside a station that ends at the ship's place turned by <paramref name="turnRadians"/> as the station then goes there,
        /// whatever its orbit: it begins where that orbit is nearest to the ship's place, no farther off than the station was as the ship came.
        /// In the <paramref name="laps"/> of the station a launch left with; with one or none known, in as many of the recorded orbit as
        /// fit: the station's lap of today would move a ship under way. Pure.
        /// </summary>
        internal bool TryMakeUpToThePlace(long laps, double seconds, double turnRadians, out LadderCircling wait)
        {
            wait = null;
            double turn = turnRadians % TwoPi, flown = 1.0 / (2.0 / place.magnitude - velocity.sqrMagnitude / gravParameter);
            double recordedLap = TwoPi * Math.Sqrt(flown * flown * flown / gravParameter);
            Vector3d there = Turned(place, turn), goes = Turned(velocity, turn);
            double part = (MeanAnomalyAt(there, there, goes) - MeanAnomalyAt(place, there, goes)) / TwoPi;
            part -= Math.Round(part);
            laps = laps > 1 ? laps : (long)Math.Max(0.0, Math.Round(seconds / recordedLap - part));
            // A wait of less than a lap is a part of the recorded one.
            double lap = laps > 0 ? seconds / (laps + part) : recordedLap, a = Math.Pow(gravParameter * lap * lap / (TwoPi * TwoPi), 1.0 / 3.0);
            Vector3d arrives = goes.normalized * Math.Sqrt(gravParameter * (2.0 / there.magnitude - 1.0 / a));
            if (!((arrives - goes).magnitude <= MaxSpeedStep * goes.magnitude)
                || !TwoBodyOrbit.TryCreate(there, arrives, gravParameter, LeaveUT + seconds, out TwoBodyOrbit orbit))
                return false;
            laps = Math.Max(1L, laps);
            orbit.GetStateAtUT(LeaveUT, out Vector3d begins, out Vector3d along);
            wait = new LadderCircling(LeaveUT, laps, seconds / laps, 0.0,
                BallisticExtrapolator.CreateSegmentStoredFrame(orbit, BodyName, LeaveUT, LeaveUT + seconds))
            {
                BeginsAside = OrbitPointJoin.ToAxes(place - begins, begins, along),
            };
            return true;
        }

        // Where on the orbit through `on`, flown there at `velocity`, the direction to `at` is: its mean anomaly.
        private double MeanAnomalyAt(in Vector3d at, in Vector3d on, in Vector3d velocity)
        {
            Vector3d up = Vector3d.Cross(on, velocity).normalized;
            Vector3d low = Vector3d.Cross(velocity, Vector3d.Cross(on, velocity)) / gravParameter - on.normalized;
            double e = low.magnitude;
            low = e > 1e-9 ? low / e : on.normalized;
            double angle = Math.Atan2(Vector3d.Dot(at, Vector3d.Cross(up, low)), Vector3d.Dot(at, low));
            double eccentric = 2.0 * Math.Atan2(Math.Sqrt(1.0 - e) * Math.Sin(0.5 * angle), Math.Sqrt(1.0 + e) * Math.Cos(0.5 * angle));
            return eccentric - e * Math.Sin(eccentric);
        }

        /// <summary>The wait of <see cref="TryMakeBeside"/> in so many laps, to the nearest one. Pure.</summary>
        internal bool TryMakeBesideForLaps(long laps, double seconds, double turnRadians, out LadderCircling wait)
        {
            if (!TryMakeBeside(seconds, turnRadians, TwoPi * laps / seconds, out wait, out bool exact) || !exact)
                return false;
            laps = Math.Max(1L, laps);
            wait = new LadderCircling(wait.AtUT, laps, seconds / laps, wait.DeltaV, wait.Orbit);
            return true;
        }

        // How stretched the orbit is that goes from half of `swept` before its low point to as far after it in that time, both at the
        // place's height; below zero where that is its high point.
        private bool TryStretch(double swept, double seconds, out double e)
        {
            const double step = 1e-6, most = 0.2;
            e = 0.0;
            for (int i = 0; i < 20; i++)
            {
                double off = SweepSeconds(swept, e) - seconds;
                if (Math.Abs(off) < 1e-6)
                    return true;
                e -= off * step / (SweepSeconds(swept, e + step) - SweepSeconds(swept, e));
                if (!(Math.Abs(e) < most))
                    return false;
            }
            return false;
        }

        private double SweepSeconds(double swept, double e)
        {
            double half = 0.5 * swept, a = place.magnitude * (1.0 + e * Math.Cos(half)) / (1.0 - e * e), b = e / (1.0 + Math.Sqrt(1.0 - e * e));
            double eccentric = half - 2.0 * Math.Atan2(b * Math.Sin(half), 1.0 + b * Math.Cos(half));
            return 2.0 * (eccentric - e * Math.Sin(eccentric)) * Math.Sqrt(a * a * a / gravParameter);
        }

        // Back at the very place every plane through it will do: the recorded one.
        private Vector3d AxisThrough(in Vector3d there)
        {
            Vector3d axis = Vector3d.Cross(place, there);
            axis = axis.magnitude <= 1e-9 * place.sqrMagnitude ? normal : axis.normalized;
            return Vector3d.Dot(axis, normal) < 0.0 ? -axis : axis;
        }

        private bool TryFly(double seconds, double turn, in Vector3d leaves, in Vector3d arrives, out LadderCircling wait)
        {
            wait = null;
            double most = (JoinsItsPlaces ? MostSpeedStepWhereItJoins : MaxSpeedStep) * velocity.magnitude;
            double burn = (leaves - velocity).magnitude, back = (Turned(velocity, turn) - arrives).magnitude;
            if (!(burn <= most) || !(back <= most)
                || !TwoBodyOrbit.TryCreate(place, leaves, gravParameter, LeaveUT, out TwoBodyOrbit orbit))
                return false;
            // No fuel is charged for it: the ship stays in the orbit it flew.
            wait = new LadderCircling(LeaveUT, 1, seconds, 0.0,
                BallisticExtrapolator.CreateSegmentStoredFrame(orbit, BodyName, LeaveUT, LeaveUT + seconds));
            return true;
        }

        private static Vector3d Turned(in Vector3d v, double radians)
        {
            double c = Math.Cos(radians), s = Math.Sin(radians);
            return new Vector3d(c * v.x - s * v.y, s * v.x + c * v.y, v.z);
        }

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "leaves=" + LeaveUT.ToString("F2", ic) + " radius=" + place.magnitude.ToString("F0", ic)
                + "m lap=" + (TwoPi / Math.Abs(Rate)).ToString("F1", ic) + "s";
        }
    }
}
