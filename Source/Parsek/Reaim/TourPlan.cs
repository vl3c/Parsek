using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>Something that has to stand under or beside the ship as it did when a piece was flown.</summary>
    internal struct TourTie
    {
        /// <summary>True: the ground of <see cref="Body"/>, which is met exactly. False: the place of the moon
        /// <see cref="Body"/> on its orbit round the piece's planet, whose miss is counted.</summary>
        internal bool Ground;
        internal string Body;
        /// <summary>The recorded instant it is read at.</summary>
        internal double RecordedUT;
        /// <summary>The station the ship docks with or leaves then, which is met exactly like a ground; null for none.</summary>
        internal TourStation Station;
        /// <summary>True when the ship leaves that station then, false when it docks.</summary>
        internal bool Undocks;

        /// <summary>True for what the launch has to find in place, false for a moon, whose miss is counted.</summary>
        internal bool IsExact => Ground || Station != null;

        /// <summary>The time after which it stands there again.</summary>
        internal double ComesBackSeconds(TourBody body)
            => Station?.LapSeconds ?? (Ground ? body.DaySeconds : body.LapSeconds);
    }

    /// <summary>A station a flight docks with, on the orbit it is on now. Immutable.</summary>
    internal sealed class TourStation
    {
        internal uint Pid { get; private set; }
        internal double LapSeconds { get; private set; }
        private readonly double passUT;
        private readonly StationLap lap;
        private readonly OrbitSegment? orbit;

        /// <summary>What a part that meets it turns about: the normal of its orbit where the planet's pole does not carry it;
        /// null for the pole.</summary>
        internal Vector3d? Axis => lap?.Axis?.Normal;

        /// <summary>Its recorded orbit is stretched so far that it does not go round evenly; no push changes that.</summary>
        internal bool IsStretched => lap?.StretchedShare > StationLap.MaxMissShareOf106;

        /// <param name="passUT">When it passes the place the flight met it at.</param>
        /// <param name="orbit">Its orbit now; null where nothing asks how fast it goes.</param>
        internal TourStation(uint pid, StationLap lap, double lapSeconds, double passUT, OrbitSegment? orbit = null)
        {
            Pid = pid;
            this.orbit = orbit;
            this.lap = lap;
            LapSeconds = lapSeconds;
            this.passUT = passUT;
        }

        /// <summary>A station round the common parent of the planets itself: no part of a flight is turned to it, it is flown
        /// to like a planet, with <see cref="Body"/> to stand for it.</summary>
        /// <param name="laterSeconds">How much later than <paramref name="recordedUT"/> the station passes the place it was
        /// at then, on the orbit it is on now.</param>
        /// <param name="recorded">That place, which the orbit may pass a little off.</param>
        internal static TourStation RoundTheRoot(
            uint pid, string root, in TwoBodyOrbit orbit, double laterSeconds, double recordedUT, Vector3d recorded)
        {
            var station = new TourStation(pid, null, orbit.Period, recordedUT + laterSeconds)
            {
                LaterSeconds = laterSeconds,
                Body = new TourBody { Name = "station-" + pid.ToString(CultureInfo.InvariantCulture), Parent = root, Orbit = orbit },
            };
            station.Body.StateAt(recordedUT + laterSeconds, out Vector3d position, out Vector3d velocity);
            OrbitAxes.TryInto(position, velocity, recorded - position, out station.off);
            return station;
        }

        /// <summary>A ship on its way round the common parent, for one that parts from it there.</summary>
        internal static TourStation OnItsWay(string name, string root, in TwoBodyOrbit orbit)
            => new TourStation(0U, null, orbit.Period, orbit.Epoch) { Body = new TourBody { Name = name, Parent = root, Orbit = orbit } };

        /// <summary>The same station on the same orbit, by where it was at another recorded time.</summary>
        internal TourStation SeenAt(double recordedUT, Vector3d recorded)
        {
            TwoBodyOrbit orbit = Body.Orbit;
            double passUT = recordedUT + LaterSeconds;
            for (int i = 0; i < SeenSteps; i++)
                passUT = StationOrbitMatch.RefinePassUT(orbit, recorded, passUT);
            TourStation seen = RoundTheRoot(Pid, Body.Parent, orbit, passUT - recordedUT, recordedUT, recorded);
            seen.Body = Body;
            return seen;
        }

        private const int SeenSteps = 4;

        /// <summary>The normal of the orbit of one round a planet or a moon, also where the pole carries it. Null without its orbit. Pure.</summary>
        internal Vector3d? NormalOf(double mu)
        {
            if (!orbit.HasValue || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit.Value, mu, out TwoBodyOrbit path))
                return null;
            path.GetStateAtUT(passUT, out Vector3d position, out Vector3d velocity);
            return Vector3d.Cross(position, velocity).normalized;
        }

        internal bool GoesAlong(in TwoBodyOrbit ship, double recordedUT, double withinSpeed)
        {
            RecordedStateAt(recordedUT, out _, out Vector3d goes);
            ship.GetStateAtUT(recordedUT, out _, out Vector3d velocity);
            return (velocity - goes).magnitude <= withinSpeed;
        }

        /// <summary>The station as a body of the common parent, null for one round a planet.</summary>
        internal TourBody Body { get; private set; }
        internal double LaterSeconds { get; private set; }
        private Vector3d off;

        /// <summary>Where such a station was at a recorded time, and how fast it went.</summary>
        internal void RecordedStateAt(double recordedUT, out Vector3d position, out Vector3d velocity)
        {
            Body.StateAt(recordedUT + LaterSeconds, out position, out velocity);
            if (OrbitAxes.TryOutOf(position, velocity, off, out Vector3d beside))
                position += beside;
        }

        /// <summary>How far it still has to go round to stand where a part turned by <paramref name="turnDeg"/> meets it, as
        /// degrees of its clock, in (-180, 180]. Pure.</summary>
        internal double LagDeg(double liveUT, double turnDeg)
            => OrbitArrivalTurn.Wrap180(lap.ClockDegrees(OrbitArrivalTurn.Wrap180(turnDeg)) - (liveUT - passUT) % LapSeconds / LapSeconds * 360.0);

        /// <summary>How much later it passes the ship's place at <paramref name="undockUT"/> than at <paramref name="dockUT"/> of
        /// <paramref name="docked"/>, the same station, both against the recording: what the lap of a pushed station makes over
        /// the time docked, within half a lap. 0 for one that was not pushed. Pure.</summary>
        internal double PushedSeconds(double undockUT, TourStation docked, double dockUT)
            => Math.IEEERemainder(passUT - undockUT - (docked.passUT - dockUT), LapSeconds);

        /// <summary>The share of a lap, in seconds, that it takes to the place a part turned by <paramref name="turnDeg"/> meets it at.
        /// It does not go round evenly on an orbit that a push made less round. Pure.</summary>
        internal double SecondsTo(double turnDeg) => lap.ClockDegrees(OrbitArrivalTurn.Wrap180(turnDeg)) / 360.0 * LapSeconds;

        /// <summary>How fast a station round a planet or a moon went at the recorded time <paramref name="ut"/>, for one that passed at
        /// <paramref name="recordedUT"/> where it passes at the time it was made with. False without its orbit. Pure.</summary>
        internal bool TryVelocityAt(double recordedUT, double ut, double mu, out Vector3d velocity)
        {
            velocity = Vector3d.zero;
            if (!orbit.HasValue || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit.Value, mu, out TwoBodyOrbit path))
                return false;
            path.GetStateAtUT(passUT + ut - recordedUT, out _, out velocity);
            return true;
        }

        /// <summary>True when the two readings of a station differ by so little that a launch meets it either way: what a live
        /// orbit trembles by must not move the launches found. Pure.</summary>
        internal bool SameAs(TourStation other, double nowUT, double metres = double.NaN)
            => Body != null ? other?.Body != null && Pid == other.Pid && (PlaceAt(nowUT) - other.PlaceAt(nowUT)).magnitude <= metres
                : other != null && other.Body == null && Pid == other.Pid && Math.Abs(LapSeconds - other.LapSeconds) <= SameLapShare * LapSeconds
                && IsSameAxis(Axis, other.Axis)
                && Math.Abs(OrbitArrivalTurn.Wrap180(LagDeg(nowUT, 0.0) - other.LagDeg(nowUT, 0.0))) <= SamePlaceDeg
                && Math.Abs(OrbitArrivalTurn.Wrap180(LagDeg(nowUT, 90.0) - other.LagDeg(nowUT, 90.0))) <= SamePlaceDeg;

        /// <summary>True for two axes read of one orbit, at two docks or at two times. Pure.</summary>
        internal static bool IsSameAxis(Vector3d? a, Vector3d? b)
            => a.HasValue == b.HasValue && (!a.HasValue || (a.Value - b.Value).magnitude <= SameAxis);

        private const double SameLapShare = 1e-6, SamePlaceDeg = 0.2, SameAxis = 0.002;

        private Vector3d PlaceAt(double ut)
        {
            Body.StateAt(ut, out Vector3d position, out _);
            return position;
        }

        internal ulong Mix(ulong digest)
        {
            if (Body != null)
            {
                Body.StateAt(0.0, out Vector3d position, out Vector3d velocity);
                foreach (double part in new[] { Pid, LaterSeconds, position.x, position.y, position.z, velocity.x, velocity.y, velocity.z })
                    digest = ReaimWindowDigest.Mix(digest, part);
                return digest;
            }
            Vector3d axis = Axis ?? Vector3d.zero;
            foreach (double part in new[] { Pid, LapSeconds, LagDeg(0.0, 90.0), axis.x, axis.y, axis.z })
                digest = ReaimWindowDigest.Mix(digest, part);
            return digest;
        }
    }

    /// <summary>
    /// A stay that gives a launch time (route-and-loop-rules.md, "Where a wait goes" and "Rare alignments" line 6): the
    /// ship stands on the ground, or goes round, for as long as what comes after needs. What was flown before it and after
    /// it are two pieces at one planet.
    /// </summary>
    internal sealed class TourStay
    {
        /// <summary>How much of a stay on the ground is always shown ("Landed and idle: about 10 seconds").</summary>
        internal const double KeptOnTheGroundSeconds = 10.0;

        /// <summary>True: the ship stands on the ground, which goes on turning, so the two pieces turn each by its own
        /// angle. False: it goes round an orbit, which stands in space.</summary>
        internal bool OnTheGround;
        /// <summary>The orbit a ship leaves at any point of a lap: a round one looks the same after a turn about its own
        /// axis, so the pieces may be turned apart by that and a part of a lap joins them. It is flown on this circle, through
        /// the place the stay begins at. Of any other orbit a launch flies whole laps, with one angle for both pieces.</summary>
        internal OrbitSegment? Round;
        /// <summary>How the ship goes on round that orbit for the part of a lap, in the wait of a flight that never leaves its planet.</summary>
        internal LowOrbitWait Leaves;
        /// <summary>The recorded time in which nothing else happens.</summary>
        internal double FromUT, UntilUT;
        /// <summary>One lap of the orbit; on the ground a stretch of standing there, which may be shown again.</summary>
        internal double LapSeconds;
        /// <summary>The most a launch may leave out.</summary>
        internal double MostCutSeconds;
        /// <summary>For laps, how long after <see cref="FromUT"/> those are left out: half a lap, or less where not even one is kept whole.</summary>
        internal double CutsAfterSeconds;
        /// <summary>Docked with a station: the laps are that one's, as long as it takes now and not as recorded.</summary>
        internal bool IsDocked;
        /// <summary>What a docked stay is longer by, besides whole laps, for the ship to leave a pushed station where it left it
        /// (<see cref="TourStation.PushedSeconds"/>).</summary>
        internal double PushedSeconds;
        /// <summary>That station as the ship docks with it and as it leaves it; null for one round the common parent.</summary>
        internal TourStation DockedAt, Left;

        /// <summary>The recorded instant the two pieces meet at.</summary>
        internal double AtUT => IsLaps ? FromUT : 0.5 * (FromUT + UntilUT);

        /// <summary>Docked with a station that goes round the common parent: the ship goes on with it for as long as the way on
        /// needs, and the pieces before and after are flown beside it wherever it is then (<see cref="TourStationVisit"/>).</summary>
        internal bool IsBesideAStation;

        /// <summary>Less than a lap was flown there, so none can be shown again: the ship goes round on a circle for all of the wait.</summary>
        internal bool HasNoWholeLap => IsLaps && UntilUT == FromUT;

        /// <summary>True for laps in an orbit, false where the ship stands with something that goes on for any time.</summary>
        internal bool IsLaps => !OnTheGround && !IsBesideAStation;

        internal static TourStay BesideAStation(double fromUT, double untilUT)
        {
            TourStay stay = Standing(fromUT, untilUT);
            stay.OnTheGround = false;
            stay.IsBesideAStation = stay.IsDocked = true;
            return stay;
        }

        /// <summary>The body-fixed samples of a stay on the ground stay on it, however long it is made.</summary>
        internal static TourStay Standing(double fromUT, double untilUT)
            => new TourStay
            {
                OnTheGround = true, FromUT = fromUT, UntilUT = untilUT, LapSeconds = 0.5 * (untilUT - fromUT),
                MostCutSeconds = Math.Max(0.0, untilUT - fromUT - KeptOnTheGroundSeconds),
            };
    }

    /// <summary>Everything flown near one child of the common parent, its moons included, or a part of it before or after
    /// a <see cref="TourStay"/>.</summary>
    internal sealed class TourPiece
    {
        internal string Planet;
        /// <summary>The recorded times it is flown between: its edges, the middle of a stay, or without an end.</summary>
        internal double FromUT = double.NegativeInfinity, UntilUT = double.PositiveInfinity;
        /// <summary>The recorded times at the edge; NaN where the flight starts or ends in the piece.</summary>
        internal double EntryUT = double.NaN, ExitUT = double.NaN;
        /// <summary>The recorded state against the planet at the edge. The speeds are those of the whole of what turns as
        /// one: a piece before whole laps in an orbit has the speed out of the piece after them, and that one the speed in.</summary>
        internal Vector3d EntryPos, EntryVel, ExitPos, ExitVel;
        internal readonly List<TourTie> Ties = new List<TourTie>();
        /// <summary>Set on a piece flown beside a station that goes round the common parent, <see cref="Planet"/> being its
        /// name then. It is not turned, and of the speeds only the sizes count.</summary>
        internal TourStationVisit Station;
        /// <summary>The whole laps a launch leaves out of the piece, in recorded order.</summary>
        internal readonly List<GhostPlaybackLogic.LoopCut> Cuts = new List<GhostPlaybackLogic.LoopCut>();

        /// <summary>Set where a big burn just past the edge belongs to the piece, which then ends with it.</summary>
        internal TourLeadOut LeadOut;
        /// <summary>The recorded time up to which it is flown in the planet's own space.</summary>
        internal double EdgeUT => LeadOut?.EdgeUT ?? UntilUT;

        internal bool HasEntry => !double.IsNaN(EntryUT);
        internal bool HasExit => !double.IsNaN(ExitUT);
        /// <summary>True when an arc leads to, or away from, what turns with this piece as one.</summary>
        internal bool ComesIn => EntryVel != Vector3d.zero;
        internal bool GoesOut => ExitVel != Vector3d.zero;
        /// <summary>True when something has to be in place for a piece this one turns with.</summary>
        internal bool TurnsWithATie;

        /// <summary>What it is turned about when that is not the planet's pole: the axis of the tilted orbit of the station it
        /// meets.</summary>
        internal Vector3d? Axis;

        /// <summary>The same where the station goes round a moon, <see cref="MoonOfTheAxis"/>: the axis that everything any
        /// ship flies there is turned about. The rest turns about the pole, and the coasts between the two are aimed
        /// (<see cref="TourMoonAim"/>).</summary>
        internal Vector3d? MoonAxis;
        internal string MoonOfTheAxis;

        internal TrajectoryMath.AxisTurn TurnBy(double deg) => TrajectoryMath.AxisTurn.About(Axis ?? TourAimer.Pole, deg);

        /// <summary>A speed of it, turned.</summary>
        internal Vector3d Turned(Vector3d v, double deg) => Axis.HasValue ? TurnBy(deg).Rotate(v) : TourAimer.RotateZ(v, deg);

        /// <summary>The turn that brings one direction to where another is, round the axis.</summary>
        internal double DegreesTo(Vector3d from, Vector3d to)
            => Axis.HasValue ? TourAimer.DegreesAbout(Axis.Value, from, to) : TourAimer.BearingDeg(to) - TourAimer.BearingDeg(from);

        /// <summary>A pass that touches no ground and no moon: nothing holds it to its planet's pole, so it may be
        /// tipped as well as turned. The ends of a flight are not, their orbits keep their tilt.</summary>
        internal bool TurnsFreely => Station != null || (ComesIn && GoesOut || AtARoundOrbit) && Ties.Count == 0 && !TurnsWithATie;
        /// <summary>True when a round orbit joins it to the other piece at its planet (<see cref="TourStay.Round"/>).</summary>
        internal bool AtARoundOrbit;

        internal void TakeEdges(TourStationVisit visit)
        {
            if (visit.HasEntry)
                FromUT = EntryUT = visit.FromUT;
            if (visit.HasExit)
                UntilUT = ExitUT = visit.UntilUT;
            EntryPos = visit.EntryPos;
            EntryVel = visit.EntryVel;
            ExitPos = visit.ExitPos;
            ExitVel = visit.ExitVel;
        }

        /// <summary>The recorded time a launch is counted from in this piece: the entry, the exit of a first piece.</summary>
        internal double AnchorUT => !double.IsNaN(CountedFromUT) ? CountedFromUT : HasEntry ? EntryUT : ExitUT;
        /// <summary>Set where it is neither: on the way to a stop near home (<see cref="TourWayThere"/>).</summary>
        internal double CountedFromUT = double.NaN;

        /// <summary>How long after the anchor the recorded instant <paramref name="recordedUT"/> is played.</summary>
        internal double PlayedSinceAnchor(double recordedUT)
            => GhostPlaybackLogic.CompressSpanUT(recordedUT, Cuts) - GhostPlaybackLogic.CompressSpanUT(AnchorUT, Cuts);

        /// <summary>How long the ship stays, 0 in a piece it does not come to or does not leave.</summary>
        internal double StaySeconds => HasEntry && HasExit ? PlayedSinceAnchor(ExitUT) : 0.0;
    }

    /// <summary>What was flown round the common parent between two pieces, or the stay that joins them.</summary>
    internal struct TourArc
    {
        /// <summary>Set when the two pieces are at one planet; the rest is then unset.</summary>
        internal TourStay Stay;
        internal double StartUT, EndUT;
        /// <summary>How long it took less the whole turns in it, which no launch flies: what its own time is measured by.</summary>
        internal double PartTurnSeconds;
        /// <summary>The middle of the longest stretch coasted on one orbit: where a launch's cut or wait goes. Not used on an arc
        /// with a <see cref="Burn"/>, whose two sides have one each.</summary>
        internal double CoastMiddleUT;
        /// <summary>The way round.</summary>
        internal bool Prograde;
        /// <summary>True when the ship flew some of it faster than any orbit round the parent.</summary>
        internal bool Open;
        /// <summary>The big burn on it that every launch makes; null for none.</summary>
        internal TourKeptBurn Burn;

        internal double Seconds => EndUT - StartUT;
    }

    /// <summary>
    /// A recorded flight as pieces near planets and the arcs between them (docs/dev/plans/plan-slingshot-missions.md
    /// section 1). Every launch keeps the pieces, each turned as a whole about its planet's pole, and aims the
    /// arcs anew.
    /// </summary>
    internal sealed partial class TourPlan
    {
        internal const string ReasonNoOrbits = "no-orbits";
        internal const string ReasonNoCommonParent = "no-common-parent";
        internal const string ReasonNeverLeft = "never-left-its-planet";
        internal const string ReasonStartsRoundTheSun = "starts-round-the-sun";
        internal const string ReasonEdge = "edge-state";
        internal const string ReasonBody = "body";
        internal const string ReasonTwoGrounds = "two-grounds-in-one-piece";
        internal const string ReasonStationFarOut = "a-station-in-no-part-of-the-flight";
        internal const string ReasonStationAndMore = "a-station-and-more-in-one-piece";
        internal const string ReasonStillGround = "ground-that-does-not-turn";

        /// <summary>A pass that turned the path by less is left out and the trip aimed as if it had not been
        /// (route-and-loop-rules.md, "Rare alignments" line 5).</summary>
        internal const double WeakPassDeg = 5.0;

        /// <summary>A recorded place this many sphere radii from the planet is still its edge.</summary>
        private const double EdgeSlack = 0.25;

        /// <summary>The recorded span a launch plays, and the ship's orbits in it.</summary>
        internal double StartUT { get; private set; }
        internal double EndUT { get; private set; }
        internal IReadOnlyList<OrbitSegment> Recorded { get; private set; }

        /// <summary>The common parent of the planets (the Sun).</summary>
        internal string Root { get; private set; }
        internal double RootMu { get; private set; }
        internal IReadOnlyList<TourPiece> Pieces { get; private set; }
        /// <summary>One between each two pieces.</summary>
        internal IReadOnlyList<TourArc> Arcs { get; private set; }
        /// <summary>The recorded orbits round the root after the last piece, one per orbit flown; empty for a
        /// flight that ends in a piece.</summary>
        internal IReadOnlyList<OrbitSegment> FreeEnd { get; private set; }
        /// <summary>The same round the parent before the first piece, of a flight that starts there, and the speed it comes to
        /// that piece with. Nothing has to be in place for it: it leads to wherever the piece begins.</summary>
        internal IReadOnlyList<OrbitSegment> FreeStart { get; private set; }
        internal Vector3d FreeStartVel { get; private set; }
        /// <summary>True for a flight from one planet to another and no further, whatever moons it passes there.</summary>
        internal bool IsDirect { get; private set; }
        /// <summary>True for a flight that leaves or docks with a station that goes round the common parent itself.</summary>
        internal bool MeetsAStationRoundTheRoot { get; private set; }
        /// <summary>True for a ship that parts from another one at <see cref="StartUT"/> (<see cref="TourParting"/>).</summary>
        internal bool Parted { get; private set; }
        /// <summary>True when it does so round the common parent: its first piece is then a point on that one's way.</summary>
        internal bool StartsAtThePoint => Parted && Pieces[0].Station != null;
        /// <summary>How it moved away from the other ship there, for the drawing alone; null when that is not known.</summary>
        internal TourParting.Drift? LeavesWith { get; set; }
        /// <summary>True when an arc is no closed orbit: the way between two planets the other methods aim is always one.</summary>
        internal bool FliesAnOpenArc
        {
            get
            {
                foreach (TourArc arc in Arcs)
                    if (arc.Open)
                        return true;
                return false;
            }
        }
        /// <summary>True when the flight passes a planet or a moon between its start and its end: only such a
        /// flight has to fit.</summary>
        internal bool PassesOthers { get; private set; }
        /// <summary>True when the ship stays at every planet between its first and its last, so that each arc has windows of
        /// its own and can take about as long as it was flown (route-and-loop-rules.md G7).</summary>
        internal bool StaysAtEach { get; private set; }

        /// <summary>The wait in the low orbit before the ship passes a moon of its first planet, null on every other flight. The moon
        /// says when it leaves that orbit, and the ground it came from when it launches: the ship goes on round for the part
        /// of a lap between them.</summary>
        internal LowOrbitWait LowOrbit { get; private set; }
        /// <summary>For a wait in whole laps: the most of them, and how much earlier or later than the moon alone says the ship then
        /// leaves, so that both the moon and the launch site are exact.</summary>
        internal int MostLowOrbitLaps { get; private set; }
        internal double MostSiteShiftSeconds { get; private set; }
        /// <summary>The ground the wait is for, null without one.</summary>
        internal TourTie? LaunchGround { get; private set; }

        /// <summary>The way to a stop at a moon of the first planet, which a launch may make last as long as the way on needs; the first
        /// piece then begins in that stop. Null on every other flight.</summary>
        internal TourWayThere WayThere { get; private set; }

        /// <summary>The ways to the stops near home, the last first: each before it leads to the stop the next one begins at.</summary>
        internal IEnumerable<TourWayThere> WaysThere
        {
            get
            {
                for (TourWayThere way = WayThere; way != null; way = way.Before)
                    yield return way;
            }
        }

        /// <summary>For each piece the moon its coasts are aimed at in every launch; null for a piece that is only turned.</summary>
        internal IReadOnlyList<TourMoonAim> MoonAims => moonAims;
        private TourMoonAim[] moonAims;
        internal void AimAt(int piece, TourMoonAim aim) => moonAims[piece] = aim;

        /// <summary>
        /// The one moon that <paramref name="piece"/> comes to or leaves and that a turn of the piece does not lead to, or null.
        /// Without ground or a station there (<paramref name="atItsOwnTime"/> false) it is that of the last piece alone, which it
        /// says the time of. A station, or ground that does not keep its side to the planet, stands in place while the moon is up
        /// to half a turn of theirs on or behind.
        /// </summary>
        internal string MoonToAimAt(int piece, ITourBodies bodies, out bool atItsOwnTime)
        {
            atItsOwnTime = false;
            TourPiece at = Pieces[piece];
            bool passes = false;
            foreach (TourTie tie in at.Ties)
            {
                if (tie.Body != at.Ties[0].Body)
                    return null;
                atItsOwnTime |= tie.IsExact;
                passes |= !tie.IsExact;
            }
            TourBody moon = passes && at.Station == null ? bodies.Find(at.Ties[0].Body) : null;
            if (moon == null || moon.Parent != at.Planet || piece == 0 && LowOrbit != null)
                return null;
            return atItsOwnTime || piece == Pieces.Count - 1 && piece > 0 && at.HasEntry && !at.HasExit && !IsInOrbit(piece - 1)
                && !moon.StandsAlikeAllRound ? moon.Name : null;
        }

        /// <summary>
        /// The one moon that <paramref name="piece"/> comes to or leaves on a flight that touches the ground of its planet, where that
        /// moon goes round with the ground (Ike): it is then never further from the turned path than its stretched orbit takes it, which
        /// the coasts to and from it can make up for. Null for any other piece: a moon at its own pace is where the ground does not say.
        /// </summary>
        internal string MoonBesideTheGround(int piece, ITourBodies bodies)
        {
            TourPiece at = Pieces[piece];
            string moon = null;
            bool ground = false;
            foreach (TourTie tie in at.Ties)
            {
                if (tie.Ground && tie.Body == at.Planet)
                    ground = true;
                else if (tie.IsExact || (moon != null && moon != tie.Body))
                    return null;
                else
                    moon = tie.Body;
            }
            if (!ground || moon == null || at.Station != null || piece == 0 && LowOrbit != null)
                return null;
            TourBody body = bodies.Find(moon), planet = bodies.Find(at.Planet);
            return body != null && planet != null && body.Parent == at.Planet && OrbitArrivalTurn.KeepsItsSide(body.LapSeconds, planet.DaySeconds) ? moon : null;
        }

        /// <summary>
        /// The one moon that <paramref name="piece"/> only passes, or ends at, with nothing else there that says when, where the moon's orbit is
        /// stretched or tilted (Ike): the piece is turned with it, and the coasts to and from it make up for the rest. Null for
        /// any other piece, and for one in or before an orbit, whose laps keep it where it was flown.
        /// </summary>
        internal string MoonOnlyPassed(int piece, ITourBodies bodies)
        {
            TourPiece at = Pieces[piece];
            if (at.Ties.Count == 0 || piece == 0 || !at.HasEntry || !at.HasExit && piece < Pieces.Count - 1 || at.Station != null || IsInOrbit(piece - 1)
                || piece < Pieces.Count - 1 && IsInOrbit(piece)
                || !at.Ties.TrueForAll(tie => !tie.IsExact && tie.Body == at.Ties[0].Body))
                return null;
            TourBody moon = bodies.Find(at.Ties[0].Body);
            return moon != null && moon.Parent == at.Planet && moon.StraysBy > NoticedShare * moon.SoiRadius ? moon.Name : null;
        }

        /// <summary>
        /// The one moon that the first piece passes, or goes round, on its way out from the ground, a station or an orbit of its planet, where the
        /// coasts to and from it have something to make up for (rules file section 12, "no jump"). With no orbit to wait in (<see cref="LowOrbit"/>)
        /// the launch site says the day, and after a station its laps do: the moon is then a few degrees off. Else the moon says when, and stands as
        /// far round as it has to, but where its orbit is stretched or tilted (Minmus) not as far out or as high. Null for any other piece.
        /// </summary>
        internal string MoonPastTheLaunchSite(int piece, ITourBodies bodies)
        {
            TourPiece at = Pieces[piece];
            if (piece != 0 || !PassesAMoonAtHome || WayThere != null || at.HasEntry || at.Station != null || Pieces.Count > 1 && IsInOrbit(0))
                return null;
            string moon = null;
            bool ground = false, station = false;
            foreach (TourTie tie in at.Ties)
            {
                if (tie.Station != null && tie.Body == at.Planet)
                    station = true;
                else if (tie.Ground && tie.Body == at.Planet)
                    ground = true;
                else if (tie.IsExact || moon != null && moon != tie.Body)
                    return null;
                else
                    moon = tie.Body;
            }
            TourBody passed = moon != null ? bodies.Find(moon) : null;
            return passed != null && passed.Parent == at.Planet && (station || ground && LowOrbit == null || passed.StraysBy > NoticedShare * passed.SoiRadius) ? moon : null;
        }

        /// <summary>True when the flight passes a moon of the planet it starts from, or stops there: only its days suit then.</summary>
        internal bool PassesAMoonAtHome { get; private set; }

        /// <summary>
        /// True when one time of arrival puts all that the last piece needs in place: one ground, or one moon that is as far out
        /// and as high at every place of its lap, with its ground too when it keeps the same side to its planet. To any other
        /// moon (Gilly) the last coast has to be aimed. Pure.
        /// </summary>
        internal bool OneTimeSuitsTheArrival(ITourBodies bodies)
        {
            List<TourTie> ties = Pieces[Pieces.Count - 1].Ties;
            if (ties.TrueForAll(tie => tie.IsExact))
                return true;
            TourBody body = bodies.Find(ties[0].Body);
            return ties.TrueForAll(tie => tie.Body == body.Name && tie.Station == null) && body.StandsAlikeAllRound
                && (ties.TrueForAll(tie => !tie.Ground) || Math.Abs(body.DaySeconds - body.LapSeconds) < LockedShare * body.LapSeconds);
        }

        /// <summary>True when the last coast is aimed at the moon the flight ends at (Gilly): it then goes to where the moon is.</summary>
        internal bool AimsAtItsLastMoon => MoonAims[Pieces.Count - 1]?.LimitsTheLaunch == true;

        /// <summary>True when a launch that steps at no moon it is aimed at goes before one that does, and a last moon that is not is come to from
        /// another side. Off for the launches of 1.0.6.</summary>
        internal bool KeepsItsMoonsInReach { get; set; }

        /// <summary>True when the ship, or the one it parted from, passed a moon of its home (<see cref="PassesAMoonAtHome"/>).</summary>
        internal bool LeftPastAMoonOfHome { get; set; }

        private const double LockedShare = 1e-3;
        // Tylo's orbit takes it 0.6% of its space off, Ike's 18%.
        internal const double NoticedShare = 0.01;

        /// <summary>The planets whose weak passes were left out, in the order flown.</summary>
        internal IReadOnlyList<string> LeftOut { get; private set; }

        /// <summary>The planets in the order flown, each once however long the ship stayed there.</summary>
        internal IEnumerable<string> Planets
        {
            get
            {
                for (int i = 0; i < Pieces.Count; i++)
                    if (i == 0 || Arcs[i - 1].Stay == null)
                        yield return Pieces[i].Planet;
            }
        }

        /// <summary>True when the pieces before and after link <paramref name="i"/> turn as one.</summary>
        internal bool TurnAsOne(int i) => IsInOrbit(i) && !Arcs[i].Stay.Round.HasValue;

        /// <summary>True when link <paramref name="i"/> is laps in an orbit.</summary>
        internal bool IsInOrbit(int i) => Arcs[i].Stay != null && Arcs[i].Stay.IsLaps;

        /// <summary>The time from the anchor of the piece before stay <paramref name="i"/> to that of the piece after it
        /// with the stay as it was recorded, but for the laps left out elsewhere.</summary>
        internal double RecordedGap(int i)
            => Pieces[i].PlayedSinceAnchor(Arcs[i].Stay.AtUT) - Pieces[i + 1].PlayedSinceAnchor(Arcs[i].Stay.AtUT);

        /// <summary>How long the ship goes on round the round orbit of stay <paramref name="i"/> for a part of a lap.</summary>
        internal double PartOfALapSeconds(int i, TourAim aim)
        {
            TourStay stay = Arcs[i].Stay;
            // Docked, it goes round as fast as the station does now.
            double lap = stay.PushedSeconds != 0.0 ? stay.LapSeconds : stay.Round is OrbitSegment circle ? circle.endUT - circle.startUT : 0.0;
            if (!stay.Round.HasValue)
                return stay.Left == null ? 0.0 : Math.IEEERemainder(
                    stay.PushedSeconds + stay.Left.SecondsTo(aim.TurnDeg[i + 1]) - stay.DockedAt.SecondsTo(aim.TurnDeg[i]), stay.LapSeconds);
            double part = stay.PushedSeconds + aim.FurtherRoundDeg[i] / 360.0 * lap;
            return stay.PushedSeconds != 0.0 ? part - Math.Floor(part / lap) * lap : part;
        }

        internal double LeastGap(int i) => RecordedGap(i) - Arcs[i].Stay.MostCutSeconds;

        /// <summary>
        /// Reads the plan from a ship's recorded orbits, as much of them as lies in the span a launch plays: a lap may
        /// only be left out where it is played at all. <paramref name="groundTouches"/> are recorded instants at
        /// which the ship stood on or flew just over the ground of the named body; there and in
        /// <paramref name="moonsMetByOthers"/> are those of the ships that came with it too, which every launch turns
        /// and times with it. <paramref name="stands"/> are times it stood on the ground while nothing else happened, and
        /// <paramref name="alone"/> says of a time that no other ship of the mission is flown in it: there a stay can be
        /// made as long as a launch needs. <paramref name="leftThere"/> says of a planet and a time that another ship of the
        /// mission stays there from then on, so that the way there is not left out. With <paramref name="parted"/> the ship leaves another
        /// one at the start of the span: the first piece only says where from (<see cref="TourParting"/>), and the first orbit is
        /// that one's. <paramref name="partings"/> are the ships that leave this one. With
        /// <paramref name="waitsAtAMoonOfHome"/> a stop at a moon on the way out lasts as long as the way on needs
        /// (<see cref="TourWayThere"/>), where <paramref name="placeAt"/> says where the ship was at a recorded time. Null with the reason
        /// when the flight has no such shape. Pure.
        /// </summary>
        internal static TourPlan Read(
            IReadOnlyList<OrbitSegment> recorded, IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            ITourBodies bodies, double spanStartUT, double spanEndUT, out string reason,
            IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers = null,
            IReadOnlyList<GhostPlaybackLogic.LoopUnit.MemberWindow> stands = null, Func<double, double, bool, bool> alone = null,
            Func<string, double, bool> leftThere = null, IReadOnlyList<TourTie> stations = null, TourShipPlaces ship = null, bool parted = false,
            TourPartings partings = null, bool keepsFarBurns = true, bool lapsAsFlown = false, SpeedLimits limits = default,
            bool waitsAtAMoonOfHome = false, Func<string, double, Vector3d?> placeAt = null)
        {
            // A wait in a low orbit turns the ship on, and a station it docks with after it may go round on another tilt: then it waits docked.
            bool waitsBeforeAStation = !waitsAtAMoonOfHome;
            TourPlan Once(HomeStop splits, out string why, bool atEachStop = false, bool turnsALittle = false, bool turnsFreely = false) => ReadOnce(recorded, groundTouches, bodies, spanStartUT, spanEndUT, out why, moonsMetByOthers,
                stands, alone, leftThere, stations, ship, parted, partings ?? new TourPartings(), keepsFarBurns, lapsAsFlown, limits, splits, atEachStop, turnsALittle, turnsFreely, placeAt, waitsBeforeAStation);
            // What is flown after the stop may be nothing a launch can time; then the flight is read as one of no stop.
            TourPlan plan = waitsAtAMoonOfHome ? Once(HomeStop.AtAMoon, out reason) : null;
            if (plan == null)
                plan = Once(HomeStop.None, out reason);
            else
                reason = null;
            // Launched to a station of home first, the launch site and the station each want their own time.
            if (plan == null && reason == ReasonStationAndMore && waitsAtAMoonOfHome && Once(HomeStop.AtHome, out _) is TourPlan docked && !docked.IsDirect)
            {
                plan = docked;
                reason = null;
            }
            // More to find in place on the way to the last stop than a turn and a time can do: it waits at the stops before it too.
            // Or it lands beside its place, turned with a tilted station there.
            if (waitsAtAMoonOfHome && (plan == null || plan.WayThere?.Plan.LandsTurnedWithAStation == true))
                // Only where nothing else has all in place are the launches kept to the small turns that lead to a tilted station too. And between
                // a tilted station of the planet and a moon only what is flown at the moon may turn for itself, as on a flight that stays near home.
                foreach ((bool turnsALittle, bool turnsFreely) in new[] { (false, false), (true, false), (true, true) })
                    foreach (HomeStop last in new[] { HomeStop.AtAMoon, HomeStop.AtHome })
                        if (Once(last, out _, true, turnsALittle, turnsFreely) is TourPlan stops && stops.WayThere?.WaitsAtEachStop == true)
                        {
                            reason = null;
                            return stops;
                        }
            if (plan == null && !waitsBeforeAStation)
            {
                waitsBeforeAStation = true;
                plan = Once(HomeStop.AtAMoon, out _) ?? Once(HomeStop.None, out reason);
                reason = plan == null ? reason : null;
            }
            return plan;
        }

        /// <summary>Where on the way out from home a flight is split at a stop (<see cref="TourWayThere"/>).</summary>
        private enum HomeStop { None, AtAMoon, AtHome }

        private static TourPlan ReadOnce(
            IReadOnlyList<OrbitSegment> recorded, IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            ITourBodies bodies, double spanStartUT, double spanEndUT, out string reason, IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers,
            IReadOnlyList<GhostPlaybackLogic.LoopUnit.MemberWindow> stands, Func<double, double, bool, bool> alone,
            Func<string, double, bool> leftThere, IReadOnlyList<TourTie> stations, TourShipPlaces ship, bool parted,
            TourPartings partings, bool keepsFarBurns, bool lapsAsFlown, SpeedLimits limits, HomeStop splits, bool atEachStop, bool turnsALittle, bool turnsFreely, Func<string, double, Vector3d?> placeAt, bool waitsBeforeAStation)
        {
            List<OrbitSegment> segments = FlownIn(recorded, spanStartUT, spanEndUT, parted);
            if (segments.Count == 0)
                return Refuse(ReasonNoOrbits, out reason);

            string root = CommonParent(segments, bodies);
            if (root == null)
                return Refuse(ReasonNoCommonParent, out reason);
            List<string> leftOut = LeaveOutWeakPasses(segments, root, groundTouches, leftThere, bodies);
            var plan = new TourPlan
            {
                LeftOut = leftOut, Limits = limits,
                Root = root, RootMu = bodies.Find(root).Mu, StartUT = spanStartUT, EndUT = spanEndUT, Recorded = segments, lapsAsFlown = lapsAsFlown, MayTurnALittle = turnsALittle, docksAtHome = waitsBeforeAStation ? null : stations,
            };
            // Round a planet the start may be its ground, and the wait of a moon before the ship leaves another method's.
            if (segments[0].bodyName == root && bodies.Find(root).Parent != null)
                return Refuse(ReasonStartsRoundTheSun, out reason);

            var pieces = new List<TourPiece>();
            var arcs = new List<TourArc>();
            List<TourStationVisit> visits = TourStationVisit.TakeOut(segments, stations, root, plan.RootMu, out reason, ship);
            if (visits == null)
                return null;
            plan.MeetsAStationRoundTheRoot = visits.Count > 0;
            plan.Parted = parted;
            if (parted && segments[0].bodyName == root)
            {
                OrbitSegment from = segments[0];
                from.startUT = spanStartUT;
                segments[0] = from;
                // A place on the way of the ship it leaves, which every launch has somewhere else.
                visits.Add(TourParting.AtThePoint(from, plan.RootMu, root));
                var withThePoint = new TourBodyMemo(bodies);
                withThePoint.Add(visits[0].Station.Body);
                bodies = withThePoint;
                from.bodyName = TourParting.PointName;
                from.endUT = spanStartUT;
                segments.Insert(0, from);
            }
            plan.FreeStart = plan.FreeEnd = new List<OrbitSegment>();
            int at = 0;
            while (at < segments.Count)
            {
                int end = at;
                string planet = PlanetOf(segments[at].bodyName, root, bodies);
                while (end < segments.Count && PlanetOf(segments[end].bodyName, root, bodies) == planet)
                    end++;
                List<OrbitSegment> run = segments.GetRange(at, end - at);
                if (planet == null && end == segments.Count)
                {
                    plan.FreeEnd = OneOrbitEach(run);
                }
                else if (planet == null && at == 0)
                {
                    plan.FreeStart = OneOrbitEach(run);
                }
                else if (planet == null)
                {
                    TourPiece left = pieces[pieces.Count - 1];
                    if (left.Station == null)
                    {
                        // What turns with the piece goes out with the speed after the burn too.
                        if (TourLeadOut.TryTake(left, bodies.Find(left.Planet), run, OneOrbitEach(run), plan.RootMu, limits))
                            for (int i = pieces.Count - 2; i >= 0 && arcs[i].Stay != null && arcs[i].Stay.IsLaps && !arcs[i].Stay.Round.HasValue; i--)
                                pieces[i].ExitVel = left.ExitVel;
                    }
                    else if (parted && pieces.Count == 1)
                        TourParting.TakeTheBurn(left, run, OneOrbitEach(run), plan.RootMu, limits);
                    TourArc arc = ReadArc(run, segments[end].startUT, plan.RootMu);
                    KeepTheBurn(ref arc, OneOrbitEach(run), plan, keepsFarBurns);
                    arcs.Add(arc);
                }
                else
                {
                    var piece = new TourPiece { Planet = planet, Station = visits.Find(v => v.Station.Body.Name == planet && v.IsAt(run[0].startUT)) };
                    if (piece.Station != null)
                    {
                        piece.TakeEdges(piece.Station);
                        if (pieces.Count == 0)
                        {
                            plan.FreeStartVel = piece.EntryVel;
                            piece.EntryVel = Vector3d.zero;
                        }
                    }
                    if (at > 0 && piece.Station == null)
                    {
                        piece.FromUT = piece.EntryUT = run[0].startUT;
                        if (!TryEdge(run[0], planet, piece.EntryUT, bodies, out piece.EntryPos, out piece.EntryVel))
                            return Refuse(ReasonEdge, out reason);
                        if (pieces.Count == 0)
                        {
                            plan.FreeStartVel = piece.EntryVel;
                            piece.EntryVel = Vector3d.zero;
                        }
                    }
                    if (end < segments.Count && piece.Station == null)
                    {
                        piece.UntilUT = piece.ExitUT = segments[end].startUT;
                        if (!TryEdge(run[run.Count - 1], planet, piece.ExitUT, bodies, out piece.ExitPos, out piece.ExitVel))
                            return Refuse(ReasonEdge, out reason);
                    }
                    // Only a way on to another planet has a time it needs; out round the Sun any will do.
                    bool leadsOn = segments.FindIndex(end, s => PlanetOf(s.bodyName, root, bodies) != null) >= 0;
                    // To the first piece a ship comes whenever the way on suits, so no stay in it needs another length.
                    // What was flown before a parting is another ship's, so the first piece after one is only where that one is.
                    TourStay stay = !leadsOn || pieces.Count == 0 && (at > 0 || parted) ? null : piece.Station != null ? piece.Station.LongestDocked(alone) : StayIn(plan, piece, run, groundTouches, stations, stands, alone, bodies, partings);
                    IReadOnlyList<KeyValuePair<string, double>> grounds = groundTouches;
                    bool leavesHome = at == 0 && !parted && piece.HasExit && (segments[0].bodyName == planet || atEachStop), passesAMoon = leavesHome && run.Exists(s => s.bodyName != planet);
                    if (passesAMoon || leavesHome && splits == HomeStop.AtHome)
                    {
                        plan.PassesAMoonAtHome = passesAMoon;
                        plan.TurnsFreelyAtItsMoon = turnsFreely;
                        if (splits != HomeStop.None && leadsOn && partings.At.Count == 0
                            && TourWayThere.Split(plan, piece, run, splits == HomeStop.AtHome, atEachStop, groundTouches, moonsMetByOthers, stations, stands, alone, bodies, placeAt, out TourPiece onward) is TourWayThere way)
                        {
                            plan.WayThere = way;
                            piece = onward;
                        }
                        // What is flown after the last stop does not.
                        plan.TurnsFreelyAtItsMoon = false;
                    }
                    if (at == 0 && plan.PassesAMoonAtHome && plan.WayThere == null)
                    {
                        plan.LowOrbit = plan.LowOrbitBeforeTheMoon(piece, run, groundTouches, moonsMetByOthers, alone, bodies, partings)
                            ?? plan.LapsBeforeTheMoon(piece, run, groundTouches, moonsMetByOthers, alone, bodies, partings);
                        if (plan.LowOrbit != null)
                        {
                            plan.LaunchGround = GroundTie(FirstIn(groundTouches, piece));
                            grounds = NotIn(groundTouches, piece);
                        }
                    }
                    foreach (TourPiece part in SplitAt(piece, stay))
                    {
                        if (pieces.Count > arcs.Count)
                            arcs.Add(new TourArc { Stay = stay });
                        pieces.Add(part);
                        // The laps of the stay itself are the launch's to leave out.
                        if (part.Station != null || parted && pieces.Count == 1)
                            continue;
                        // So are those of the stop near home it begins in.
                        double lapsFromUT = stay != null && !stay.OnTheGround && part.FromUT == stay.AtUT ? stay.UntilUT
                            : pieces.Count == 1 && plan.WayThere != null ? plan.WayThere.Stay.UntilUT : part.FromUT;
                        reason = ReadTiesAndCuts(plan, part, Between(run, part), lapsFromUT, grounds, moonsMetByOthers, stations, bodies, partings);
                        if (reason != null)
                            return null;
                        // The clock cannot stand at a time a launch leaves out.
                        if (plan.LowOrbit != null)
                            part.Cuts.RemoveAll(cut => plan.LowOrbit.LeaveUT > cut.StartUT && plan.LowOrbit.LeaveUT <= cut.StartUT + cut.LengthSeconds);
                    }
                    if (stay != null && stay.IsLaps && !TryJoin(pieces[pieces.Count - 2], pieces[pieces.Count - 1], stay))
                        return Refuse(ReasonStationAndMore, out reason);
                }
                at = end;
            }
            // From an orbit round the Sun to one planet is a trip like one from a planet, with an aimed way there.
            if (pieces.Count == 0 || plan.FreeStart.Count > 0 && arcs.Count == 0 && plan.FreeEnd.Count == 0)
                return Refuse(ReasonStartsRoundTheSun, out reason);
            if (!pieces[0].HasExit)
                return Refuse(ReasonNeverLeft, out reason);
            for (int i = 0; stations != null && i < stations.Count; i++)
                if (stations[i].Station.Body == null && !pieces.Exists(p => HasTheDock(p, stations[i])) && !plan.WaysThere.Any(way => HasTheDock(way.Piece, stations[i]) || way.Plan.ReadBetweenMoons(stations[i])))
                    return Refuse(ReasonStationFarOut, out reason);
            plan.Pieces = pieces;
            plan.Arcs = arcs;
            plan.moonAims = new TourMoonAim[pieces.Count];
            plan.IsDirect = arcs.FindAll(arc => arc.Stay == null).Count == 1 && plan.FreeStart.Count == 0 && plan.FreeEnd.Count == 0;
            // The moon of the first planet is back in place within days of any launch.
            plan.PassesOthers = !plan.IsDirect || PassesAMoon(segments.FindAll(s => s.startUT > pieces[0].ExitUT), segments[0].bodyName, bodies);
            plan.StaysAtEach = arcs.Count > 0;
            for (int a = 1; a < arcs.Count; a++)
                plan.StaysAtEach &= arcs[a - 1].Stay != null || arcs[a].Stay != null;
            reason = null;
            return plan;
        }

        // A ship's recorded orbits in a span, in order.
        private static List<OrbitSegment> FlownIn(IReadOnlyList<OrbitSegment> recorded, double spanStartUT, double spanEndUT, bool parted)
        {
            var segments = new List<OrbitSegment>();
            for (int i = 0; recorded != null && i < recorded.Count; i++)
            {
                OrbitSegment s = recorded[i];
                s.startUT = Math.Max(s.startUT, spanStartUT);
                s.endUT = Math.Min(s.endUT, spanEndUT);
                // The orbit of the ship another one parts from may be known at that time alone.
                if (!s.isPredicted && !string.IsNullOrEmpty(s.bodyName) && (s.endUT > s.startUT || parted && s.endUT == s.startUT && s.startUT == spanStartUT))
                    segments.Add(s);
            }
            segments.SortCounted((a, b) => a.startUT != b.startUT ? a.startUT.CompareTo(b.startUT) : a.endUT.CompareTo(b.endUT));
            return segments;
        }

        private static bool HasTheDock(TourPiece piece, TourTie dock) => piece.Ties.Exists(tie => tie.Station != null && tie.RecordedUT == dock.RecordedUT);

        /// <summary>
        /// The way to a stop at <paramref name="moon"/>, or from one there back to the planet (null: at the planet itself) as a plan of its own (<see cref="TourWayThere"/>): the part of
        /// <paramref name="whole"/> up to <paramref name="untilUT"/>, which it is counted from. Its ground says nothing of its own when it
        /// comes round with the moon (<paramref name="groundComesWithTheMoon"/>). With <paramref name="before"/> it begins at the stop that one leads to.
        /// Null when two things in it each want their own time. Pure.
        /// </summary>
        internal static TourPlan OfAWayThere(TourPlan flight, TourPiece whole, List<OrbitSegment> flown, double untilUT, string moon, bool groundComesWithTheMoon,
            IReadOnlyList<KeyValuePair<string, double>> groundTouches, IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers, IReadOnlyList<TourTie> stations,
            Func<double, double, bool, bool> alone, ITourBodies bodies, TourWayThere before, bool betweenStations)
        {
            var piece = new TourPiece { Planet = whole.Planet, UntilUT = untilUT, CountedFromUT = untilUT };
            if (before != null)
                piece.FromUT = before.Stay.AtUT;
            var plan = new TourPlan
            {
                waitsBetweenGroundAndStation = moon == null || betweenStations, WaitsBetweenStations = betweenStations, MayTurnALittle = flight.MayTurnALittle, WayThere = before, TurnsFreelyAtItsMoon = flight.TurnsFreelyAtItsMoon,
                LeftOut = new List<string>(), Limits = flight.Limits, Root = flight.Root, RootMu = flight.RootMu, StartUT = before != null ? piece.FromUT : flight.StartUT, EndUT = untilUT,
                lapsAsFlown = flight.lapsAsFlown, Recorded = Between(flown, piece), Pieces = new[] { piece }, Arcs = new TourArc[0],
                FreeStart = new List<OrbitSegment>(), FreeEnd = new List<OrbitSegment>(), moonAims = new TourMoonAim[1], PassesAMoonAtHome = moon != null,
            };
            var run = new List<OrbitSegment>(plan.Recorded);
            var partings = new TourPartings();
            var home = new List<KeyValuePair<string, double>>();
            var there = new List<KeyValuePair<string, double>>();
            for (int i = 0; groundTouches != null && i < groundTouches.Count; i++)
                if (groundTouches[i].Value <= untilUT && groundTouches[i].Value >= piece.FromUT)
                    (groundTouches[i].Key == moon ? there : home).Add(groundTouches[i]);
            // From a stop it leaves when it suits.
            plan.LowOrbit = before != null ? null : flight.LowOrbitBeforeTheMoon(piece, run, home, moonsMetByOthers, alone, bodies, partings);
            if (plan.LowOrbit != null)
                plan.LaunchGround = GroundTie(FirstIn(home, piece));
            List<KeyValuePair<string, double>> grounds = plan.LowOrbit != null ? NotIn(home, piece) : home;
            if (!groundComesWithTheMoon)
                grounds.AddRange(there);
            if (ReadTiesAndCuts(plan, piece, run, before != null ? before.Stay.UntilUT : piece.FromUT, grounds, moonsMetByOthers, stations, bodies, partings) != null
                || !piece.Ties.TrueForAll(tie => tie.IsExact || tie.Body == moon) || moon != null && !piece.Ties.Exists(tie => !tie.IsExact))
                return null;
            // From stop to stop at one moon the ship goes along with it, and only what it leaves and comes to there has to be in place.
            bool staysThere = moon != null && run.Count > 0 && run.TrueForAll(s => s.bodyName == moon);
            if (staysThere && !(groundComesWithTheMoon && there.Count > 0))
                piece.Ties.RemoveAll(tie => !tie.IsExact);
            plan.LandsTurnedWithAStation = there.Count > 0 && piece.MoonAxis.HasValue;
            if (plan.LandsTurnedWithAStation && before == null && betweenStations)
                return null;
            if (!TurnAboutWhatItLeaves(piece, before, moon, there.Count > 0, staysThere, bodies))
                return null;
            // Laps before a landing are kept: the ground goes on under them. And the clock cannot stand at a time a launch leaves out.
            double comesUT = run.Find(s => s.bodyName == moon).startUT;
            piece.Cuts.RemoveAll(cut => there.Count > 0 && cut.StartUT + cut.LengthSeconds > comesUT
                || plan.LowOrbit != null && plan.LowOrbit.LeaveUT > cut.StartUT && plan.LowOrbit.LeaveUT <= cut.StartUT + cut.LengthSeconds);
            flight.CountsLapsAnew |= plan.CountsLapsAnew;
            return plan;
        }

        // The axis the way to a stop near home is turned about, by what it leaves. False: none does.
        private static bool TurnAboutWhatItLeaves(TourPiece piece, TourWayThere before, string moon, bool landsThere, bool staysThere, ITourBodies bodies)
        {
            // From a tilted station down to the ground of its moon: the landing is exact, and that comes round about the pole.
            if (before != null && landsThere)
            {
                // One that goes round against the pole about an axis of its own is not where that turn has it.
                if (piece.Ties.Exists(tie => tie.Station != null && tie.Station.Axis.HasValue && tie.Station.Axis.Value.z < 0.0))
                    return false;
                piece.MoonAxis = null;
                piece.MoonOfTheAxis = null;
            }
            // The same from a station of the planet down to the ground there, and up to one from its ground.
            if (moon == null && piece.Ties.Exists(tie => tie.Ground))
                piece.Axis = null;
            // Turned about the axis of the station it leaves, it leaves right beside that one, however little the pole is off it.
            if ((before != null && !before.Stay.IsLaps || staysThere && piece.Ties.Count > 0) && piece.Ties.TrueForAll(tie => tie.Station != null && tie.Body == piece.Ties[0].Body))
            {
                Vector3d? axis = piece.Ties[0].Station.NormalOf(bodies.Find(piece.Ties[0].Body).Mu);
                // One the pole carries is timed about the pole, also where it goes round against the turn.
                if (axis.HasValue && !piece.Ties[0].Station.Axis.HasValue && axis.Value.z < 0.0)
                    axis = -axis.Value;
                if (!staysThere)
                    piece.Axis = axis ?? piece.Axis;
                else if (axis.HasValue)
                {
                    piece.MoonAxis = axis;
                    piece.MoonOfTheAxis = moon;
                }
            }
            // The same on its way back to the planet: what is flown at the moon is turned about that axis.
            else if (before?.Moon != null && !landsThere && !piece.MoonAxis.HasValue && piece.Ties.Find(tie => tie.Undocks && tie.Body == moon).Station is TourStation left
                && left.NormalOf(bodies.Find(moon).Mu) is Vector3d about)
            {
                piece.MoonAxis = about.z < 0.0 ? -about : about;
                piece.MoonOfTheAxis = moon;
            }
            return true;
        }

        /// <summary>The recorded times piece <paramref name="piece"/> is flown between. A recorded time before the span
        /// belongs to the first piece, one after it to the last: a dropped stage may outlast the flight. The way to a stop near home
        /// (<see cref="WayThere"/>) belongs to the first piece too.</summary>
        internal double FromUT(int piece) => piece == 0 && WayThere != null ? double.NegativeInfinity : Pieces[piece].FromUT;

        internal double UntilUT(int piece) => Pieces[piece].UntilUT;

        /// <summary>When the piece begins that is flown beside a station round the root, with a dock at
        /// <paramref name="dockUT"/> in it (or right after it, for one read on the way in); NaN for any other station.</summary>
        internal double BesideFromUT(uint stationPid, double dockUT)
        {
            for (int i = Pieces.Count - 1; i >= 0; i--)
                if (Pieces[i].Station != null && Pieces[i].Station.Station.Pid == stationPid && dockUT >= Pieces[i].FromUT - BesideSlackSeconds)
                    return ArrivesUT(i);
            return double.NaN;
        }

        private const double BesideSlackSeconds = 1.0;

        /// <summary>The start of all that was flown at the planet of a piece, over the stays in it.</summary>
        internal double ArrivesUT(int piece)
        {
            while (piece > 0 && Arcs[piece - 1].Stay != null)
                piece--;
            return Pieces[piece].FromUT;
        }

        // The end of all that was flown at the planet of a piece, over the stays in it.
        private double LeavesUT(int piece)
        {
            while (piece < Arcs.Count && Arcs[piece].Stay != null)
                piece++;
            return Pieces[piece].UntilUT;
        }

        /// <summary>The piece flown at <paramref name="recordedUT"/>, -1 on the way between two planets. Pure.</summary>
        internal int PieceAt(double recordedUT)
        {
            for (int i = 0; i < Pieces.Count; i++)
                if (recordedUT >= FromUT(i) && recordedUT <= UntilUT(i))
                    return i;
            return -1;
        }

        /// <summary>
        /// Leaves of the recorded time <paramref name="from"/> to <paramref name="until"/> what a launch draws of a
        /// recording that is the ship's own up to <paramref name="lineUntilUT"/>. Only the ship flies the arcs; one it left
        /// stays at that planet, and a stage or a lander at the one it was recorded at first. False when that is nothing.
        /// Pure.
        /// </summary>
        internal bool Clip(double lineUntilUT, ref double from, ref double until)
        {
            if (lineUntilUT > from)
            {
                if (lineUntilUT < until)
                    until = PieceAt(lineUntilUT) >= 0 ? Math.Min(until, LeavesUT(PieceAt(lineUntilUT))) : lineUntilUT;
                return true;
            }
            for (int i = 0; i < Pieces.Count; i++)
            {
                double start = Math.Max(from, FromUT(i)), end = Math.Min(until, LeavesUT(i));
                if (end <= start)
                    continue;
                from = start;
                until = end;
                return true;
            }
            return false;
        }

        // Takes the orbits near a planet out of the flight where they only led past it and hardly turned the path: the arcs
        // before and after it become one. Neither captured nor pushed there, and nothing stayed.
        private static List<string> LeaveOutWeakPasses(
            List<OrbitSegment> segments, string root, IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            Func<string, double, bool> leftThere, ITourBodies bodies)
        {
            var leftOut = new List<string>();
            for (int at = 0; at < segments.Count; )
            {
                int end = at;
                string planet = PlanetOf(segments[at].bodyName, root, bodies);
                bool passes = planet != null && at > 0;
                while (end < segments.Count && PlanetOf(segments[end].bodyName, root, bodies) == planet)
                    passes &= segments[end++].eccentricity >= 1.0;
                // No orbit is recorded on the ground, so a ship that landed off its way in has only that way here.
                for (int i = 0; passes && end < segments.Count && groundTouches != null && i < groundTouches.Count; i++)
                    passes = groundTouches[i].Value < segments[at].startUT || groundTouches[i].Value > segments[end].startUT
                        || PlanetOf(groundTouches[i].Key, root, bodies) != planet;
                if (passes && end < segments.Count
                    && TryEdge(segments[at], planet, segments[at].startUT, bodies, out _, out Vector3d entry)
                    && TryEdge(segments[end - 1], planet, segments[end].startUT, bodies, out _, out Vector3d exit)
                    && IsWeak(entry, exit) && !(leftThere?.Invoke(planet, segments[at].startUT) ?? false))
                {
                    leftOut.Add(planet);
                    segments.RemoveRange(at, end - at);
                    continue;
                }
                at = end;
            }
            return leftOut;
        }

        /// <summary>True when a pass did next to nothing: it turned the path by less than <see cref="WeakPassDeg"/>, and no burn
        /// there changed the speed by more than such a turn would have. Pure.</summary>
        internal static bool IsWeak(Vector3d entry, Vector3d exit)
            => KeptFirstLeg.BendDegrees(entry, exit) < WeakPassDeg
                && Math.Abs(exit.magnitude - entry.magnitude) < WeakPassDeg * Math.PI / 180.0 * entry.magnitude;

        private static TourPlan Refuse(string why, out string reason)
        {
            reason = why;
            return null;
        }

        // The body every other one of the flight goes round, however many levels down.
        private static string CommonParent(List<OrbitSegment> segments, ITourBodies bodies)
        {
            foreach (OrbitSegment candidate in segments)
            {
                bool all = true;
                foreach (OrbitSegment s in segments)
                    all = all && (s.bodyName == candidate.bodyName || PlanetOf(s.bodyName, candidate.bodyName, bodies) != null);
                if (all)
                    return candidate.bodyName;
            }
            return null;
        }

        /// <summary>The child of <paramref name="root"/> that <paramref name="body"/> is, or goes round; null for the
        /// root itself and for a body elsewhere.</summary>
        internal static string PlanetOf(string body, string root, ITourBodies bodies)
        {
            for (int guard = 0; guard < 16; guard++)
            {
                TourBody b = bodies.Find(body);
                if (b?.Parent == null)
                    return null;
                if (b.Parent == root)
                    return body;
                body = b.Parent;
            }
            return null;
        }

        private static List<OrbitSegment> OneOrbitEach(List<OrbitSegment> run)
        {
            var orbits = new List<OrbitSegment>();
            foreach (OrbitSegment s in run)
            {
                if (orbits.Count == 0
                    || !TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(orbits[orbits.Count - 1], s))
                {
                    orbits.Add(s);
                    continue;
                }
                OrbitSegment longer = orbits[orbits.Count - 1];
                longer.endUT = s.endUT;
                orbits[orbits.Count - 1] = longer;
            }
            return orbits;
        }

        private static void KeepTheBurn(ref TourArc arc, List<OrbitSegment> orbits, TourPlan plan, bool keepsFarBurns)
        {
            TourKeptBurn burn = TourKeptBurn.Read(orbits, arc.EndUT, plan.RootMu, (some, until) => ReadArc(some, until, plan.RootMu), plan.BurnsNotKept, plan.Limits);
            if (burn != null && !keepsFarBurns)
                plan.BurnsNotKept.Add(burn + ": the launches keep the timing they had");
            else if (burn != null)
            {
                arc.Burn = burn;
                plan.FarBurns.Add(burn);
                arc.PartTurnSeconds = burn.PartTurnSeconds;
            }
        }

        /// <summary>The speeds a launch may differ by.</summary>
        internal SpeedLimits Limits { get; private set; }

        // Laps are counted on the orbits they were flown on (ReaimLoiterCompressor.DetectRuns).
        private bool lapsAsFlown;

        /// <summary>True when that counts laps of it another way than by the first orbit of their wait, as 1.0.6 did.</summary>
        internal bool CountsLapsAnew { get; private set; }

        private List<ReaimLoiterCompressor.LoiterRun> LapsIn(List<OrbitSegment> run, ITourBodies bodies)
        {
            List<ReaimLoiterCompressor.LoiterRun> laps = ReaimLoiterCompressor.DetectRuns(run, n => bodies.Find(n)?.Mu ?? double.NaN, lapsAsFlown: lapsAsFlown);
            CountsLapsAnew |= laps.Exists(some => some.CountedAsFlown);
            return laps;
        }

        /// <summary>The big burns far from any planet that every launch makes.</summary>
        internal readonly List<TourKeptBurn> FarBurns = new List<TourKeptBurn>();
        /// <summary>The big burns far from any planet that no launch makes, each with the reason, for the log.</summary>
        internal readonly List<string> BurnsNotKept = new List<string>();

        /// <summary>The kept burn that is flown at <paramref name="recordedUT"/>; null for none. Pure.</summary>
        internal TourKeptBurn BurnAt(double recordedUT)
        {
            foreach (TourKeptBurn burn in FarBurns)
                if (recordedUT >= burn.FromUT && recordedUT <= burn.UT)
                    return burn;
            return null;
        }

        private static TourArc ReadArc(List<OrbitSegment> run, double endUT, double mu)
        {
            var arc = new TourArc { StartUT = run[0].startUT, EndUT = endUT, Prograde = true };
            List<OrbitSegment> orbits = OneOrbitEach(run);
            double turns = 0.0, longest = 0.0, lap = 0.0;
            for (int i = 0; i < orbits.Count; i++)
            {
                OrbitSegment o = orbits[i];
                arc.Open |= o.eccentricity >= 1.0;
                double seconds = (i + 1 < orbits.Count ? orbits[i + 1].startUT : endUT) - o.startUT;
                double period = ReaimLoiterCompressor.OrbitalPeriod(o.semiMajorAxis, mu);
                if (!double.IsNaN(period) && o.eccentricity < 1.0)
                    turns += seconds / period;
                if (!(seconds > longest))
                    continue;
                longest = seconds;
                lap = double.IsNaN(period) ? 0.0 : period;
                arc.CoastMiddleUT = o.startUT + 0.5 * seconds;
                arc.Prograde = o.inclination <= 90.0;
            }
            arc.PartTurnSeconds = arc.Seconds - Math.Floor(turns) * lap;
            // Laps on orbits of very different lengths: the count of one does not fit the other.
            if (!(arc.PartTurnSeconds > 0.1 * lap))
                arc.PartTurnSeconds = Math.Min(arc.Seconds, lap > 0.0 ? 0.5 * lap : arc.Seconds);
            return arc;
        }

        private static bool TryEdge(OrbitSegment segment, string planet, double ut, ITourBodies bodies,
            out Vector3d position, out Vector3d velocity)
        {
            position = velocity = Vector3d.zero;
            TourBody body = bodies.Find(planet);
            if (segment.bodyName != planet
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, body.Mu, out TwoBodyOrbit orbit))
                return false;
            orbit.GetStateAtUT(ut, out position, out velocity);
            double ratio = position.magnitude / body.SoiRadius;
            return Math.Abs(ratio - 1.0) <= EdgeSlack && velocity.sqrMagnitude > 0.0;
        }

        // The stay at a planet the ship comes to and leaves again that a launch may make shorter or longer: the longest it
        // stood on the ground, else the longest it went round one orbit. Null for a pass, and where the way out hangs on
        // the way in: another ship is flown meanwhile, or there is ground or a station to be met on both sides of the laps. Laps
        // docked with the station bring it back to where the ship leaves it, so they may be such a stay. Other laps round a
        // moon stay as recorded: the moon would carry the ship off to another place to leave it from.
        private static TourStay StayIn(TourPlan plan, TourPiece piece, List<OrbitSegment> run,
            IReadOnlyList<KeyValuePair<string, double>> groundTouches, IReadOnlyList<TourTie> stations,
            IReadOnlyList<GhostPlaybackLogic.LoopUnit.MemberWindow> stands, Func<double, double, bool, bool> alone, ITourBodies bodies, TourPartings partings)
        {
            if (!piece.HasEntry || !piece.HasExit)
                return null;
            double longest = TourStay.KeptOnTheGroundSeconds;
            TourStay stay = null;
            for (int i = 0; stands != null && i < stands.Count; i++)
                if (stands[i].StartUT > piece.EntryUT && stands[i].EndUT < piece.ExitUT && stands[i].EndUT - stands[i].StartUT > longest)
                {
                    longest = stands[i].EndUT - stands[i].StartUT;
                    stay = TourStay.Standing(stands[i].StartUT, stands[i].EndUT);
                }
            if (stay != null || alone == null)
                return stay;
            foreach (ReaimLoiterCompressor.LoiterRun laps in plan.LapsIn(run, bodies))
            {
                if (!(laps.StartUT > piece.EntryUT))
                    continue;
                foreach (KeyValuePair<double, double> part in BetweenDocks(laps, stations, partings))
                {
                    TourStation with = DockedWith(stations, part.Key, part.Value, out TourTie docks, out TourTie leaves);
                    if (with == null && laps.BodyName != piece.Planet)
                        continue;
                    double lap = with?.LapSeconds ?? laps.PeriodSeconds;
                    long whole = part.Key == laps.StartUT && part.Value == laps.EndUT ? laps.WholeRevs : (long)Math.Floor((part.Value - part.Key) / lap);
                    double end = part.Key + whole * lap;
                    if (!(end - part.Key > longest) || !alone(part.Key, end, true))
                        continue;
                    bool before = false, after = false;
                    for (int i = 0; groundTouches != null && i < groundTouches.Count; i++)
                        Beside(groundTouches[i].Value, piece, part.Key, ref before, ref after);
                    for (int i = 0; with == null && stations != null && i < stations.Count; i++)
                        Beside(stations[i].RecordedUT, piece, part.Key, ref before, ref after);
                    if (before && after)
                        continue;
                    longest = end - part.Key;
                    stay = new TourStay { FromUT = part.Key, UntilUT = end, LapSeconds = lap, MostCutSeconds = (whole - 1) * lap, IsDocked = with != null };
                    if (with != null && with.Body == null)
                    {
                        stay.DockedAt = docks.Station;
                        stay.Left = with;
                        stay.PushedSeconds = with.PushedSeconds(leaves.RecordedUT, docks.Station, docks.RecordedUT);
                    }
                    if (TryCircleAt(run, part.Key, bodies.Find(laps.BodyName).Mu, out OrbitSegment circle))
                        stay.Round = circle;
                }
            }
            return stay;
        }

        private static void Beside(double tieUT, TourPiece piece, double ut, ref bool before, ref bool after)
        {
            before |= tieUT >= piece.EntryUT && tieUT <= ut;
            after |= tieUT > ut && tieUT <= piece.ExitUT;
        }

        // Laps cut at each dock and undock in them and where a ship leaves for good: a launch that flies more or fewer may not
        // play one of those twice or never.
        private static IEnumerable<KeyValuePair<double, double>> BetweenDocks(ReaimLoiterCompressor.LoiterRun laps, IReadOnlyList<TourTie> stations, TourPartings partings)
        {
            var at = new List<double> { laps.StartUT, laps.EndUT };
            foreach (double parts in partings.At)
                if (parts > laps.StartUT && parts < laps.EndUT)
                {
                    at.Add(parts - ClearOfADockSeconds);
                    at.Add(parts + ClearOfADockSeconds);
                }
            for (int i = 0; stations != null && i < stations.Count; i++)
                if (stations[i].RecordedUT > laps.StartUT && stations[i].RecordedUT < laps.EndUT)
                {
                    at.Add(stations[i].RecordedUT - ClearOfADockSeconds);
                    at.Add(stations[i].RecordedUT + ClearOfADockSeconds);
                }
            at.Sort();
            for (int i = 1; i < at.Count; i += 2)
                if (at[i] > at[i - 1])
                    yield return new KeyValuePair<double, double>(at[i - 1], at[i]);
        }

        private const double ClearOfADockSeconds = 1.0;

        // The station the ship is docked with from one time to the other; null for none.
        private static TourStation DockedWith(IReadOnlyList<TourTie> stations, double fromUT, double untilUT, out TourTie docks, out TourTie leaves)
        {
            docks = leaves = default;
            for (int i = 1; stations != null && i < stations.Count; i++)
                if (stations[i].Undocks && !stations[i - 1].Undocks && stations[i].Station.Pid == stations[i - 1].Station.Pid
                    && stations[i - 1].RecordedUT <= fromUT && stations[i].RecordedUT >= untilUT)
                {
                    docks = stations[i - 1];
                    leaves = stations[i];
                    return stations[i].Station;
                }
            return null;
        }

        // The circle through the place the ship is at, in the plane of its orbit. False when that orbit is not round.
        private static bool TryCircleAt(List<OrbitSegment> run, double ut, double mu, out OrbitSegment circle)
        {
            circle = default;
            foreach (OrbitSegment s in run)
            {
                if (!(ut >= s.startUT && ut < s.endUT))
                    continue;
                if (!LowOrbitWait.IsRound(s) || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, mu, out TwoBodyOrbit orbit))
                    return false;
                orbit.GetStateAtUT(ut, out Vector3d position, out Vector3d velocity);
                Vector3d along = Vector3d.Cross(Vector3d.Cross(position, velocity), position).normalized * Math.Sqrt(mu / position.magnitude);
                if (!TwoBodyOrbit.TryCreate(position, along, mu, ut, out TwoBodyOrbit round))
                    return false;
                circle = BallisticExtrapolator.CreateSegmentStoredFrame(round, s.bodyName, ut, ut + round.Period);
                return true;
            }
            return false;
        }

        private static IEnumerable<TourPiece> SplitAt(TourPiece whole, TourStay stay)
        {
            if (stay == null)
                return new[] { whole };
            var before = new TourPiece { Planet = whole.Planet, Station = whole.Station, FromUT = whole.FromUT, UntilUT = stay.AtUT,
                EntryUT = whole.EntryUT, EntryPos = whole.EntryPos, EntryVel = whole.EntryVel };
            var after = new TourPiece { Planet = whole.Planet, Station = whole.Station, FromUT = stay.AtUT, UntilUT = whole.UntilUT,
                ExitUT = whole.ExitUT, ExitPos = whole.ExitPos, ExitVel = whole.ExitVel };
            return new[] { before, after };
        }

        // The two pieces with an orbit between them turn as one, or about its axis against each other: then one of them may
        // have nothing that has to be in place. False when both have, and it would turn them about two axes.
        private static bool TryJoin(TourPiece before, TourPiece after, TourStay stay)
        {
            before.TurnsWithATie = after.TurnsWithATie = before.Ties.Count + after.Ties.Count > 0;
            if (before.Ties.Count > 0 && after.Ties.Count > 0)
            {
                stay.Round = null;
                // One station read at two docks has two axes that differ in the last digits.
                if (!TourStation.IsSameAxis(before.Axis, after.Axis) || !TourStation.IsSameAxis(before.MoonAxis, after.MoonAxis))
                    return false;
            }
            before.AtARoundOrbit = after.AtARoundOrbit = stay.Round.HasValue;
            if (stay.Round.HasValue)
                return true;
            before.Axis = after.Axis = before.Axis ?? after.Axis;
            if (before.MoonAxis.HasValue && after.MoonAxis.HasValue)
                before.MoonAxis = after.MoonAxis;
            before.ExitVel = after.ExitVel;
            after.EntryVel = before.EntryVel;
            return true;
        }

        private static List<OrbitSegment> Between(List<OrbitSegment> run, TourPiece part)
        {
            var own = new List<OrbitSegment>();
            foreach (OrbitSegment recorded in run)
            {
                OrbitSegment s = recorded;
                s.startUT = Math.Max(s.startUT, part.FromUT);
                s.endUT = Math.Min(s.endUT, part.UntilUT);
                if (s.endUT > s.startUT)
                    own.Add(s);
            }
            return own;
        }

        private static TourTie GroundTie(KeyValuePair<string, double> touch)
            => new TourTie { Ground = true, Body = touch.Key, RecordedUT = touch.Value };

        private static KeyValuePair<string, double> FirstIn(IReadOnlyList<KeyValuePair<string, double>> touches, TourPiece piece)
        {
            KeyValuePair<string, double> first = default;
            foreach (KeyValuePair<string, double> touch in touches)
                if (touch.Value >= piece.FromUT && touch.Value <= piece.UntilUT && (first.Key == null || touch.Value < first.Value))
                    first = touch;
            return first;
        }

        private static List<KeyValuePair<string, double>> NotIn(IReadOnlyList<KeyValuePair<string, double>> touches, TourPiece piece)
        {
            var rest = new List<KeyValuePair<string, double>>();
            foreach (KeyValuePair<string, double> touch in touches)
                if (!(touch.Value >= piece.FromUT && touch.Value <= piece.UntilUT))
                    rest.Add(touch);
            return rest;
        }

        // The wait in the round, level orbit the ship left for the first moon it passes. Null without one.
        private LowOrbitWait LowOrbitBeforeTheMoon(TourPiece piece, List<OrbitSegment> run,
            IReadOnlyList<KeyValuePair<string, double>> groundTouches, IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers,
            Func<double, double, bool, bool> alone, ITourBodies bodies, TourPartings partings)
        {
            int moon = run.FindIndex(s => s.bodyName != piece.Planet);
            int low = moon <= 0 ? -1 : run.FindLastIndex(moon - 1, s => LowOrbitWait.IsRound(s) && LowOrbitWait.IsLevel(s));
            if (low < 0 || DocksBetween(piece.Planet, run[low].endUT, run[moon].startUT) || !MayWaitAtTheEndOf(run[low], piece, groundTouches, moonsMetByOthers, alone, bodies, partings))
                return null;
            TourBody planet = bodies.Find(piece.Planet);
            LowOrbitWait wait = LowOrbitWait.AtTheEndOf(run[low], 0u, planet.Mu);
            return wait != null && wait.MostSeconds(2.0 * Math.PI / planet.DaySeconds) <= MostLapsInLowOrbit * wait.LapSeconds ? wait : null;
        }

        // The stations no low orbit is waited in before; null where that counts for none.
        private IReadOnlyList<TourTie> docksAtHome;

        private bool DocksBetween(string planet, double fromUT, double untilUT)
        {
            for (int i = 0; docksAtHome != null && i < docksAtHome.Count; i++)
                if (docksAtHome[i].Body == planet && docksAtHome[i].RecordedUT > fromUT && docksAtHome[i].RecordedUT < untilUT)
                    return true;
            return false;
        }

        // From a stretched or tilted orbit the ship leaves at the recorded place alone, so it goes round in whole laps, and what the
        // launch site then still lacks is shared: the ship leaves a little off the best time, with all of it turned to
        // where the moon is by then. The shortest lap it flew clear of the planet is the one it waits in.
        private LowOrbitWait LapsBeforeTheMoon(TourPiece piece, List<OrbitSegment> run,
            IReadOnlyList<KeyValuePair<string, double>> groundTouches, IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers,
            Func<double, double, bool, bool> alone, ITourBodies bodies, TourPartings partings)
        {
            int moon = run.FindIndex(s => s.bodyName != piece.Planet), low = -1;
            TourBody planet = bodies.Find(piece.Planet), passed = bodies.Find(run[moon].bodyName);
            // The way to the moon goes round the planet too: nothing that gets that high is an orbit to wait in.
            double highest = passed.Orbit.SemiMajorAxis * (1.0 - passed.Orbit.Eccentricity) - passed.SoiRadius;
            for (int i = 0; i < moon; i++)
                if (!run[i].isPredicted && run[i].eccentricity < 1.0 && run[i].semiMajorAxis * (1.0 - run[i].eccentricity) > planet.ClearRadius
                    && run[i].semiMajorAxis * (1.0 + run[i].eccentricity) < highest
                    && (low < 0 || run[i].semiMajorAxis <= SameLap * run[low].semiMajorAxis))
                    low = i;
            if (low < 0 || !(planet.ClearRadius > 0.0) || run.Exists(s => s.bodyName != piece.Planet && s.bodyName != run[moon].bodyName)
                || !MayWaitAtTheEndOf(run[low], piece, groundTouches, moonsMetByOthers, alone, bodies, partings))
                return null;
            LowOrbitWait wait = LowOrbitWait.InWholeLaps(run[low], 0u, planet.Mu);
            double groundRate = 360.0 / planet.DaySeconds, moonRate = TourAimer.BearingRateDeg(passed);
            double gap = 2.0 * MostOffForTheSiteDeg * Math.Abs(1.0 - groundRate / moonRate);
            MostLowOrbitLaps = wait == null ? -1 : LowOrbitWait.LapsForEveryPlace(groundRate * wait.LapSeconds, gap, (int)MostLapsInLowOrbit);
            if (MostLowOrbitLaps < 0)
                return null;
            MostSiteShiftSeconds = MostOffForTheSiteDeg / Math.Abs(moonRate);
            return wait;
        }

        // How far the way out may be off its best direction for the launch site: a part of the corner a launch may have.
        private const double MostOffForTheSiteDeg = 4.0;
        // Orbits of one coast differ a little where the warp changed.
        private const double SameLap = 1.0 + ReaimLoiterCompressor.DefaultSameOrbitRelThreshold;

        // The ship came up from the ground of its planet before that orbit and stood nowhere since, no other ship met a moon before,
        // and nothing else of the mission is there as it leaves. What stands on the ground counts: after the wait it would be
        // turned off its place with the way out.
        private static bool MayWaitAtTheEndOf(in OrbitSegment orbit, TourPiece piece,
            IReadOnlyList<KeyValuePair<string, double>> groundTouches, IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers,
            Func<double, double, bool, bool> alone, ITourBodies bodies, TourPartings partings)
        {
            // A ship that left before the wait is turned with what was flown before it, wherever it goes.
            if (groundTouches == null || alone == null || partings.AnyIn(double.NegativeInfinity, orbit.endUT))
                return false;
            bool stood = false;
            foreach (KeyValuePair<string, double> touch in groundTouches)
            {
                if (!(touch.Value >= piece.FromUT && touch.Value <= piece.UntilUT))
                    continue;
                if (touch.Key != piece.Planet || touch.Value > orbit.startUT)
                    return false;
                stood = true;
            }
            for (int i = 0; moonsMetByOthers != null && i < moonsMetByOthers.Count; i++)
                if (moonsMetByOthers[i].Value <= orbit.endUT)
                    return false;
            return stood && Math.Abs(bodies.Find(piece.Planet).DaySeconds) > 0.0
                && alone(orbit.endUT - AloneSeconds, orbit.endUT + AloneSeconds, false);
        }

        // High up the ship hardly moves over the ground, and the place it waits for takes days to come: then the days of
        // the launch site decide, as without a low orbit.
        private const double MostLapsInLowOrbit = 12.0;

        private const double AloneSeconds = 1.0;

        private static string ReadTiesAndCuts(TourPlan plan, TourPiece piece, List<OrbitSegment> run, double lapsFromUT,
            IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers, IReadOnlyList<TourTie> stations, ITourBodies bodies, TourPartings partings)
        {
            double from = piece.FromUT, until = piece.UntilUT;
            string ground = null;
            foreach (KeyValuePair<string, double> touch in GroundsAndMeetings(piece, groundTouches, partings))
            {
                TourBody body = bodies.Find(touch.Key);
                if (body == null)
                    continue;
                if (ground != null && ground != body.Name && !(plan.TurnsFreelyAtItsMoon && (ground == piece.Planet || body.Name == piece.Planet)))
                    return ReasonTwoGrounds;
                if (!(Math.Abs(body.DaySeconds) > 0.0))
                    return ReasonStillGround;
                ground = body.Name;
                piece.Ties.Add(GroundTie(touch));
            }
            uint station = 0;
            for (int i = 0; stations != null && i < stations.Count; i++)
            {
                if (!(stations[i].RecordedUT >= from && stations[i].RecordedUT <= until))
                    continue;
                // Two things that each want their own time: a wait in between is not built, but for the wait of a flight that stays at home.
                if (ground != null && !plan.waitsBetweenGroundAndStation || station != 0 && station != stations[i].Station.Pid && !(plan.WaitsBetweenStations && MayBothBeInPlace(piece, stations[i], plan.MayTurnALittle))
                    || stations[i].Body != piece.Planet && bodies.Find(stations[i].Body)?.Parent != piece.Planet)
                    return ReasonStationAndMore;
                station = stations[i].Station.Pid;
                if (stations[i].Body == piece.Planet)
                    piece.Axis = stations[i].Station.Axis;
                else if (stations[i].Station.Axis.HasValue && !TurnsAtTheMoon(piece, run, stations[i], partings))
                    return ReasonStationAndMore;
                piece.Ties.Add(stations[i]);
            }
            for (int i = 0; i < run.Count; i++)
                if (run[i].bodyName != piece.Planet && (i == 0 || run[i - 1].bodyName != run[i].bodyName))
                    piece.Ties.Add(new TourTie { Body = run[i].bodyName, RecordedUT = run[i].startUT });
            for (int i = 0; moonsMetByOthers != null && i < moonsMetByOthers.Count; i++)
                if (moonsMetByOthers[i].Value >= from && moonsMetByOthers[i].Value <= until)
                    piece.Ties.Add(new TourTie { Body = moonsMetByOthers[i].Key, RecordedUT = moonsMetByOthers[i].Value });
            // A ship that burns all the way from the moon's edge to its ground has no orbit there.
            string at = piece.Ties.Find(tie => tie.IsExact && tie.Body != piece.Planet).Body;
            if (at != null && !piece.Ties.Exists(tie => !tie.IsExact && tie.Body == at))
                piece.Ties.Add(new TourTie { Body = at, RecordedUT = piece.Ties.Find(tie => tie.IsExact && tie.Body == at).RecordedUT });
            // A moon comes back in place round the pole, which does not bring a tilted station back.
            if (piece.Axis.HasValue && !plan.TurnsFreelyAtItsMoon && piece.Ties.Exists(tie => !tie.IsExact))
                return ReasonStationAndMore;
            piece.Ties.Sort((a, b) => a.RecordedUT.CompareTo(b.RecordedUT));

            foreach (List<OrbitSegment> part in CutAt(run, partings))
                foreach (GhostPlaybackLogic.LoopCut cut in ReaimLoiterCompressor.CutsOf(plan.LapsIn(part, bodies)))
                    if (cut.StartUT >= lapsFromUT && MayCut(piece, run, cut))
                        piece.Cuts.Add(cut);
            return null;
        }

        // Two stations round one body: a turn about the axis of the one has it in place, and a time the other (TourSide). Or one of them is at the moon the ship comes to or from.
        private static bool MayBothBeInPlace(TourPiece piece, TourTie dock, bool onAnotherTilt)
            => piece.Ties.TrueForAll(tie => tie.Station != null && (tie.Body != dock.Body ? tie.Body == piece.Planet || dock.Body == piece.Planet
                : onAnotherTilt || tie.Station.Pid == dock.Station.Pid || TourStation.IsSameAxis(tie.Station.Axis, dock.Station.Axis)));

        // The times the ship stands on the ground in this piece. The ships it meets there are tied at once.
        private static List<KeyValuePair<string, double>> GroundsAndMeetings(
            TourPiece piece, IReadOnlyList<KeyValuePair<string, double>> groundTouches, TourPartings partings)
        {
            var grounds = new List<KeyValuePair<string, double>>();
            for (int i = 0; groundTouches != null && i < groundTouches.Count; i++)
                if (groundTouches[i].Value >= piece.FromUT && groundTouches[i].Value <= piece.UntilUT)
                    grounds.Add(groundTouches[i]);
            foreach (KeyValuePair<double, TourTie> met in partings.Met)
                if (met.Key >= piece.FromUT && met.Key <= piece.UntilUT)
                {
                    if (met.Value.Ground)
                        grounds.Add(new KeyValuePair<string, double>(met.Value.Body, met.Value.RecordedUT));
                    else
                        piece.Ties.Add(met.Value);
                }
            return grounds;
        }

        // Has the piece turn about the axis of the tilted station at its moon. False where a ship goes its own way from there:
        // its piece begins with one turn, the pole's.
        private static bool TurnsAtTheMoon(TourPiece piece, List<OrbitSegment> run, in TourTie dock, TourPartings partings)
        {
            string moon = dock.Body;
            foreach (OrbitSegment s in run)
                if (s.bodyName == moon && partings.AnyIn(s.startUT, s.endUT))
                    return false;
            piece.MoonAxis = dock.Station.Axis;
            piece.MoonOfTheAxis = moon;
            return true;
        }

        // The orbits up to each time a ship leaves this one for good, and after the last: laps are left out on either side of it.
        private static IEnumerable<List<OrbitSegment>> CutAt(List<OrbitSegment> run, TourPartings partings)
        {
            var at = new List<double>(partings.At) { double.PositiveInfinity };
            at.Sort();
            double from = double.NegativeInfinity;
            foreach (double until in at)
            {
                yield return Between(run, new TourPiece { FromUT = from, UntilUT = until });
                from = until;
            }
        }

        // A lap may go where nothing that has to be in place comes both before and after it. Laps round a moon
        // carry the ship along with it, so the way back from that moon counts as such a thing too.
        private static bool MayCut(TourPiece piece, List<OrbitSegment> run, GhostPlaybackLogic.LoopCut cut)
        {
            bool before = false, after = false;
            foreach (TourTie tie in piece.Ties)
            {
                // Another ship lands, or comes to a moon, while this one goes round.
                if (tie.RecordedUT > cut.StartUT && tie.RecordedUT < cut.StartUT + cut.LengthSeconds)
                    return false;
                before |= tie.RecordedUT <= cut.StartUT;
                after |= tie.RecordedUT > cut.StartUT;
            }
            if (before && after)
                return false;
            string body = null;
            bool leavesMoon = false;
            foreach (OrbitSegment s in run)
            {
                if (s.startUT <= cut.StartUT)
                    body = s.bodyName;
                else
                    leavesMoon |= s.bodyName != body;
            }
            return body == piece.Planet || !(leavesMoon || piece.HasExit);
        }

        private static bool PassesAMoon(List<OrbitSegment> segments, string first, ITourBodies bodies)
        {
            string last = segments[segments.Count - 1].bodyName;
            foreach (OrbitSegment s in segments)
                if (s.bodyName != first && s.bodyName != last && bodies.Find(s.bodyName)?.Parent != null
                    && !GoesRound(first, s.bodyName, bodies) && !GoesRound(last, s.bodyName, bodies))
                    return true;
            return false;
        }

        private static bool GoesRound(string body, string other, ITourBodies bodies)
        {
            for (int guard = 0; body != null && guard < 16; guard++)
            {
                body = bodies.Find(body)?.Parent;
                if (body == other)
                    return true;
            }
            return false;
        }
    }
}
