using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The turn of one window of a looped flight that starts at a moon
    /// (<c>Reaim.MoonLaunchTurns</c>, todo REAIM-MOON-LAUNCH): up to the recorded instant the ship leaves
    /// the planet's SOI everything is drawn <see cref="Degrees"/> further round the planet's pole than it
    /// was recorded. The orbits are handed out turned; a recorded ground-fixed sample drawn at its recorded
    /// place in space (a body the flight only orbits) takes the turn here, as seconds of its body's spin. On
    /// a body the flight stood on, the ground itself has turned by it with the moon's orbit.
    ///
    /// <para>A moon whose orbit is tilted (Minmus) does not go round the planet's pole, so there the turn
    /// is about the moon's own orbit normal, for both bodies: no number of seconds of spin says it, and the
    /// samples take it as a rotation (<see cref="TiltOf"/>). Plain numbers.</para>
    ///
    /// <para>The turn of a window that ends in orbit round its target, or at a moon of it, is one too
    /// (<see cref="AtArrival"/>): nothing waits for the target to spin there, so a recorded ground-fixed sample drawn at its recorded
    /// place in space has to take the turn its orbits took.</para>
    /// </summary>
    internal sealed class LaunchSideTurn : ITiltedTurn
    {
        private readonly string planet, moon;
        private readonly double planetDaySeconds, moonDaySeconds;
        private readonly LaunchTurnAxis axis;
        private TurnedBodies atArrival; // those of a turn made AtArrival, their days by dayOf
        private Func<string, double> dayOf;
        // Set on a flight from a moon of a moon only: the moon that one goes round, and how much further both are turned.
        private string outerMoon;
        private double outerDaySeconds, outerExtraDegrees, moonExtraDegrees;
        // Set on a flight that leaves a tilted station round its moon only: the turn there, and the moon's own frame.
        private TrajectoryMath.AxisTurn? atTheMoon;
        private double moonInitialRotationDeg;
        private bool isTimedToAStation;
        private readonly Func<string, double, double> groundAngleDeg; // null on every turn but one OfPiece

        internal double Degrees { get; }
        /// <summary>The turn of a tour's part in the frame stored elements live in; none on any other turn.</summary>
        public TrajectoryMath.AxisTurn Whole { get; }
        /// <summary>The recorded instant the turn begins: the arrival at the target on a turn made
        /// <see cref="AtArrival"/>, else the start of the flight.</summary>
        internal double StartUT { get; private set; } = double.NegativeInfinity;
        /// <summary>The recorded instant the ship leaves the planet's SOI: nothing is turned from here on.</summary>
        internal double EndUT { get; }

        /// <summary>Set on a flight that rides the ground up to this recorded instant and turns from it on
        /// (<see cref="FromTheWait"/>): the body it stood on has then not turned under it by the same angle.</summary>
        internal double? LeavesTheGroundAtUT { get; private set; }

        internal LaunchSideTurn(double degrees, double endUT,
            string planet, double planetDaySeconds, string moon, double moonDaySeconds, LaunchTurnAxis axis = null)
        {
            Degrees = degrees;
            EndUT = endUT;
            this.planet = planet;
            this.planetDaySeconds = planetDaySeconds;
            this.moon = moon;
            this.moonDaySeconds = moonDaySeconds;
            this.axis = axis;
        }

        /// <summary>The turn of the orbits round the target, and round the moons of it the flight ends at, from
        /// <paramref name="arrivalUT"/> on, each about its body's pole by its own angle
        /// (<see cref="TurnedBodies.DegreesOn"/>). Pure.</summary>
        internal static LaunchSideTurn AtArrival(
            double degrees, double arrivalUT, in TurnedBodies turned, Func<string, double> daySecondsOf)
            => new LaunchSideTurn(degrees, double.PositiveInfinity, turned.Planet, daySecondsOf(turned.Planet), turned.Moon, 0.0, turned.Axis)
                { StartUT = arrivalUT, atArrival = turned, dayOf = daySecondsOf };

        /// <summary>This turn on a flight that starts at a moon of <paramref name="moonOfThePlanet"/>: what was
        /// flown round either is turned by so many degrees more than round the planet.</summary>
        internal LaunchSideTurn Past(
            string moonOfThePlanet, double daySeconds, double extraDegrees, double extraDegreesAtTheStart)
        {
            outerMoon = moonOfThePlanet;
            outerDaySeconds = daySeconds;
            outerExtraDegrees = extraDegrees;
            moonExtraDegrees = extraDegreesAtTheStart;
            return this;
        }

        /// <summary>This turn on a flight that leaves a station round its moon and is aimed on the way: what was flown
        /// there is turned with the station, by so many degrees more than round the planet.</summary>
        internal LaunchSideTurn FromTheStation(double extraDegrees)
        {
            moonExtraDegrees = extraDegrees;
            return this;
        }

        /// <summary>The same from a station on a tilted orbit, which goes round by <paramref name="turn"/> about its own
        /// normal.</summary>
        internal LaunchSideTurn FromTheStation(TrajectoryMath.AxisTurn turn, double moonInitialRotationDegrees)
        {
            atTheMoon = turn;
            moonInitialRotationDeg = moonInitialRotationDegrees;
            return this;
        }

        /// <summary>This turn on a flight that goes up from the ground to a station and waits docked there at
        /// <paramref name="holdUT"/>. Pure.</summary>
        internal LaunchSideTurn FromTheWait(double holdUT)
        {
            LeavesTheGroundAtUT = BeginsAtUT = holdUT;
            return this;
        }

        /// <summary>The same for a flight that waits landed, and goes on from the ground: what follows
        /// <paramref name="holdUT"/> stands on it. Pure.</summary>
        internal LaunchSideTurn FromTheLiftoff(double holdUT)
        {
            BeginsAtUT = holdUT;
            return this;
        }

        /// <summary>The recorded instant a launch-side turn begins, on a flight with another leg before it.</summary>
        internal double BeginsAtUT { get; private set; } = double.NegativeInfinity;

        /// <summary>The same for an arrival timed to a station round <paramref name="target"/>: about the pole, or
        /// about the normal of the station's tilted orbit (<paramref name="axis"/>). Pure.</summary>
        internal static LaunchSideTurn AtStation(
            double degrees, double arrivalUT, string target, double targetDaySeconds, LaunchTurnAxis axis)
            => new LaunchSideTurn(degrees, double.PositiveInfinity, target, targetDaySeconds, null, 0.0, axis)
                { StartUT = arrivalUT, isTimedToAStation = true, atArrival = target, dayOf = _ => targetDaySeconds };

        // The turn before and after a wait in an orbit on the way, on an arrival that has one (WithWayOn).
        private LaunchSideTurn wayIn, wayOn;

        /// <summary>This arrival with everything flown from <paramref name="fromUT"/> on round the target turned
        /// <paramref name="extraDegrees"/> further: the ship waits there in the orbit it flies, for its moon or for the
        /// next station. Round the
        /// moons it is turned as before. Asked again, the ship waits once more on the way after that one. The turn itself for no
        /// degrees.</summary>
        internal LaunchSideTurn WithWayOn(double fromUT, double extraDegrees)
        {
            if (extraDegrees == 0.0 && wayOn == null)
                return this;
            LaunchSideTurn last = this;
            while (last.wayOn != null)
                last = last.wayOn;
            last.wayOn = new LaunchSideTurn(Degrees + extraDegrees, EndUT, planet, planetDaySeconds, moon, moonDaySeconds)
            {
                StartUT = fromUT, atArrival = atArrival.MoonsTurnedLess(extraDegrees), dayOf = dayOf, wayIn = this,
                isTimedToAStation = isTimedToAStation,
            };
            return this;
        }

        /// <summary>This arrival with everything flown from <paramref name="fromUT"/> on drawn over the ground it was
        /// recorded over: the ship waits docked until its landing place has come round. Pure.</summary>
        internal LaunchSideTurn StandingFrom(double fromUT)
        {
            wayOn = new LaunchSideTurn(0.0, EndUT, planet, planetDaySeconds, moon, moonDaySeconds)
            {
                StartUT = fromUT, atArrival = atArrival, dayOf = dayOf, wayIn = this, isTimedToAStation = isTimedToAStation,
                Stands = true,
            };
            return this;
        }

        /// <summary>The same for each of <paramref name="ways"/>, in their order.</summary>
        internal LaunchSideTurn WithWaysOn(IReadOnlyList<Parsek.Reaim.WayOn> ways)
        {
            for (int i = 0; i < (ways?.Count ?? 0); i++)
                WithWayOn(ways[i].FromUT, ways[i].ExtraDegrees);
            return this;
        }

        /// <summary>Which of the turns of an arrival that waits in an orbit (<see cref="WithWayOn"/>) holds for what
        /// was flown at <paramref name="recordedUT"/>; the turn itself on every other. Pure.</summary>
        internal LaunchSideTurn At(double recordedUT)
        {
            LaunchSideTurn turn = wayIn ?? this;
            while (turn.wayOn != null && recordedUT >= turn.wayOn.StartUT)
                turn = turn.wayOn;
            return turn;
        }

        /// <summary>The turn of everything flown near <paramref name="planet"/> between two recorded instants of a tour
        /// (<c>Reaim.TourLaunch</c>), in the frame stored elements live in: every body there takes it, so it asks how far
        /// round a body's ground stands by <paramref name="groundAngleDeg"/> (NaN for an unknown one). At
        /// <paramref name="moon"/>, when given, it is <paramref name="atTheMoon"/> instead. Pure.</summary>
        internal static LaunchSideTurn OfPiece(TrajectoryMath.AxisTurn turn, double startUT, double endUT, string planet,
            Func<string, double, double> groundAngleDeg, string moon = null, TrajectoryMath.AxisTurn atTheMoon = default(TrajectoryMath.AxisTurn))
            => new LaunchSideTurn(turn, startUT, endUT, planet, groundAngleDeg) { ownTurnAt = moon, wholeAtTheMoon = atTheMoon };

        /// <summary>No turn at all between two recorded instants of a tour: what is drawn stands on the ground, which a
        /// launch may make last longer or shorter than recorded. Pure.</summary>
        internal static LaunchSideTurn OnTheGround(double startUT, double endUT)
            => new LaunchSideTurn(default(TrajectoryMath.AxisTurn), startUT, endUT, null, null) { Stands = true };

        /// <summary>True on a turn made <see cref="OnTheGround"/>, and on the part of one made
        /// <see cref="StandingFrom"/>.</summary>
        internal bool Stands { get; private set; }

        // On a tour's part only: the moon that is turned about an axis of its own, and that turn.
        private string ownTurnAt;
        private TrajectoryMath.AxisTurn wholeAtTheMoon;

        /// <summary>The turn of a tour's part for what is flown near <paramref name="bodyName"/>, in the frame of
        /// <see cref="Whole"/>. Pure.</summary>
        internal TrajectoryMath.AxisTurn WholeOn(string bodyName)
            => ownTurnAt != null && string.Equals(bodyName, ownTurnAt, StringComparison.Ordinal) ? wholeAtTheMoon : Whole;

        private LaunchSideTurn(TrajectoryMath.AxisTurn turn, double startUT, double endUT, string planet,
            Func<string, double, double> groundAngleDeg)
        {
            Whole = turn;
            StartUT = startUT;
            EndUT = endUT;
            this.planet = planet;
            this.groundAngleDeg = groundAngleDeg;
        }

        /// <summary>True when the turn's (first) body is <paramref name="bodyName"/>. Pure.</summary>
        internal bool IsAt(string bodyName) => string.Equals(bodyName, planet, StringComparison.Ordinal);

        /// <summary>True on a turn made <see cref="AtArrival"/>.</summary>
        internal bool IsArrival => !double.IsNegativeInfinity(StartUT);

        /// <summary>True when the turn is a rotation (about the moon's tilted orbit normal, or any one of a tour's), not a
        /// number of seconds of spin.</summary>
        public bool Tilts => axis != null || groundAngleDeg != null || atTheMoon.HasValue;

        /// <summary>The turn of a sample on <paramref name="bodyName"/> in that body's own frame as it stands
        /// at <paramref name="ut"/>; false on any other body and on a turn about the pole. Pure.</summary>
        public bool TiltOf(string bodyName, double ut, out TrajectoryMath.AxisTurn turn)
        {
            turn = default(TrajectoryMath.AxisTurn);
            if (groundAngleDeg != null)
            {
                double stands = groundAngleDeg(bodyName, ut);
                turn = WholeOn(bodyName).InFrameAt(stands);
                return !double.IsNaN(stands);
            }
            if (axis == null && !atTheMoon.HasValue)
                return false;
            bool atPlanet = string.Equals(bodyName, planet, StringComparison.Ordinal);
            if (!atPlanet && !string.Equals(bodyName, moon, StringComparison.Ordinal))
                return false;
            double day = atPlanet ? planetDaySeconds : moonDaySeconds;
            if (atTheMoon.HasValue)
            {
                // About the pole the frame it is said in does not matter.
                turn = atPlanet ? TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), Degrees)
                    : atTheMoon.Value.InFrameAt(moonInitialRotationDeg + (day != 0.0 ? 360.0 * (ut / day) : 0.0));
                return true;
            }
            double rotation = (atPlanet ? axis.PlanetInitialRotationDeg : axis.MoonInitialRotationDeg)
                + (day != 0.0 ? 360.0 * (ut / day) : 0.0);
            turn = axis.Turn(Degrees, bodyName).InFrameAt(rotation);
            return true;
        }

        /// <summary>The longitude shift (seconds of <paramref name="bodyName"/>'s spin, positive is back)
        /// that turns a sample there forward by <see cref="Degrees"/> (and what <see cref="Past"/> adds); 0 on any other body and on a turn that
        /// <see cref="Tilts"/>. Pure.</summary>
        internal double ShiftSecondsFor(string bodyName)
        {
            if (Tilts)
                return 0.0;
            if (IsArrival)
                return atArrival.Covers(bodyName)
                    ? -atArrival.DegreesOn(bodyName, Degrees) / 360.0 * dayOf(bodyName) : 0.0;
            if (string.Equals(bodyName, planet, StringComparison.Ordinal))
                return -Degrees / 360.0 * planetDaySeconds;
            if (string.Equals(bodyName, moon, StringComparison.Ordinal))
                return -(Degrees + moonExtraDegrees) / 360.0 * moonDaySeconds;
            return outerMoon != null && string.Equals(bodyName, outerMoon, StringComparison.Ordinal)
                ? -(Degrees + outerExtraDegrees) / 360.0 * outerDaySeconds : 0.0;
        }
    }

    /// <summary>
    /// The mirror of the launch-side cut at the target (todo REAIM-LANDING-CAPTURE-BURN-STEP): a looped
    /// landing skips whole revolutions of its parking orbit there and the hold stands the planet right for
    /// the landing, so until the cut the planet has turned further than it had by the time still to be cut.
    /// The recorded samples before the cut (the capture burn) are turned back by it, onto the orbits of the
    /// window. Decided by <c>GhostPlaybackLogic.DecideArrivalCutShift</c>. Plain numbers, immutable.
    /// </summary>
    internal sealed class ArrivalCutShift
    {
        private readonly double[] cutEnds, cutLengths;
        private readonly HashSet<int> untouched;

        /// <summary>The recorded arrival in the target's sphere of influence: nothing is shifted before it.</summary>
        internal double StartUT { get; }
        /// <summary>The end of the last cut: nothing is shifted from here on.</summary>
        internal double EndUT { get; }

        /// <param name="untouched">Committed indices drawn on the unit's clock that this shift leaves alone:
        /// they are on the ground or in the space of another body then. Null for none.</param>
        internal ArrivalCutShift(double startUT, double[] cutEnds, double[] cutLengths, HashSet<int> untouched)
        {
            StartUT = startUT;
            this.cutEnds = cutEnds;
            this.cutLengths = cutLengths;
            this.untouched = untouched;
            EndUT = double.NegativeInfinity;
            foreach (double end in cutEnds)
                EndUT = Math.Max(EndUT, end);
        }

        /// <summary>False for a recording the shift leaves alone. Pure.</summary>
        internal bool Covers(int index) => untouched == null || !untouched.Contains(index);

        /// <summary>The time still to be cut at recorded time <paramref name="recordedUT"/> (seconds,
        /// positive is back), 0 outside [<see cref="StartUT"/>, <see cref="EndUT"/>). Pure.</summary>
        internal double ShiftAt(double recordedUT)
        {
            // The negated comparison also refuses a NaN time.
            if (!(recordedUT >= StartUT && recordedUT < EndUT))
                return 0.0;
            double left = 0.0;
            for (int i = 0; i < cutEnds.Length; i++)
                if (cutEnds[i] > recordedUT)
                    left += cutLengths[i];
            return left;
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

        /// <summary>The recorded sphere-of-influence exit: from here on no launch-side cut shifts anything.</summary>
        internal double EndUT { get; }

        /// <summary>The same shift at the target, null on every unit but a landing that cuts its parking
        /// orbit there.</summary>
        internal ArrivalCutShift ArrivalCut { get; set; }

        private LaunchCutClock withoutArrivalCut, turnsAlone;

        /// <summary>True on <see cref="TurnsAlone"/>: the shift of a frame is the one stamped beside it.</summary>
        internal bool ShiftsNothing { get; private set; }

        /// <summary>The turns of this clock without its shift, for a ship on its station approach (which has a shift of
        /// its own); null when nothing is turned.</summary>
        internal LaunchCutClock TurnsAlone
            => Turn == null && FirstLegTurn == null && ArrivalTurn == null && pieceTurns == null ? null
                : turnsAlone ?? (turnsAlone = new LaunchCutClock(new double[0], new double[0], double.NegativeInfinity)
                {
                    InertialConicBody = InertialConicBody, Turn = Turn, FirstLegTurn = FirstLegTurn, ArrivalTurn = ArrivalTurn,
                    pieceTurns = pieceTurns, planetOf = planetOf, ShiftsNothing = true,
                });

        /// <summary>This clock for committed index <paramref name="index"/>: without <see cref="ArrivalCut"/>
        /// where that leaves the recording alone, else this object.</summary>
        internal LaunchCutClock ForIndex(int index)
            => ArrivalCut == null || ArrivalCut.Covers(index) ? this
                : withoutArrivalCut ?? (withoutArrivalCut = new LaunchCutClock(cutEnds, cutLengths, EndUT)
                    { InertialConicBody = InertialConicBody, Turn = Turn, FirstLegTurn = FirstLegTurn, ArrivalTurn = ArrivalTurn });

        /// <summary>Set on the clock of a wait round a launch moon: that moon, whose recorded orbits are
        /// drawn where they stand in space on every lap (<c>LoopTurnBack.TurnedConicBodies</c>). The moon
        /// turns under them through the wait, and the recorded time of a lap does not tell which lap it is. Set
        /// too on a turned launch from that moon's ground, whose window hands its orbits out turned.</summary>
        internal string InertialConicBody { get; set; }

        /// <summary>The window's turn, null on every unit but a moon launch that turns.</summary>
        internal LaunchSideTurn Turn { get; set; }

        /// <summary>The turn of what was flown before a wait on the way (<c>Reaim.ClimbToStation.Carried</c>), up to its
        /// end; null on every other unit.</summary>
        internal LaunchSideTurn FirstLegTurn { get; set; }

        /// <summary>The turn the window's orbits round its target took, null on every window but a turned one
        /// that ends in orbit there or at a moon of it.</summary>
        internal LaunchSideTurn ArrivalTurn { get; private set; }

        // A tour's turns in time order, null on every other unit.
        private LaunchSideTurn[] pieceTurns;

        /// <summary>The clock of one launch of a tour: it shifts nothing (the replay offset carries every sample of a
        /// tour, <see cref="LoopTurnBackBodies.DrawnInSpace"/>) and turns each part near a planet by its own turn.</summary>
        /// <param name="pieceTurns">The turns, in time order.</param>
        /// <param name="planetOf">The planet a body is or goes round, null for the one the planets go round.</param>
        internal static LaunchCutClock OfTour(LaunchSideTurn[] pieceTurns, Func<string, string> planetOf)
            => new LaunchCutClock(new double[0], new double[0], double.NegativeInfinity) { pieceTurns = pieceTurns, planetOf = planetOf };

        private Func<string, string> planetOf;

        /// <summary>True on a tour for the body its planets go round. Pure.</summary>
        internal bool IsBetweenPlanets(string bodyName) => planetOf != null && planetOf(bodyName) == null;

        /// <summary>True on a tour for a body near a planet that no part of the flight is at then. A sample over its ground
        /// takes no turn there: right for a ship that stands on it, the one that is drawn from samples then. A sample above the
        /// ground would stay over its spot too; nothing here asks what the ship was doing. Pure.</summary>
        internal bool IsLeftBehind(string bodyName, double recordedUT)
            => planetOf?.Invoke(bodyName) is string planet && PieceTurnAt(recordedUT)?.IsAt(planet) != true;

        /// <summary>The window's turn at recorded time <paramref name="recordedUT"/>: <see cref="Turn"/>
        /// before its end, <see cref="ArrivalTurn"/> from its start on, a tour's own for the part flown then, else
        /// null. Pure.</summary>
        internal LaunchSideTurn TurnAt(double recordedUT)
            => pieceTurns != null
                ? PieceTurnAt(recordedUT)
                : Turn != null && recordedUT < Turn.EndUT && recordedUT >= Turn.BeginsAtUT ? Turn
                : FirstLegTurn != null && recordedUT < FirstLegTurn.EndUT ? FirstLegTurn
                : ArrivalTurn != null && recordedUT >= ArrivalTurn.StartUT ? ArrivalTurn.At(recordedUT) : null;

        private LaunchSideTurn PieceTurnAt(double recordedUT)
        {
            foreach (LaunchSideTurn t in pieceTurns)
                if (recordedUT >= t.StartUT && recordedUT <= t.EndUT)
                    return t;
            return null;
        }

        /// <summary>This clock (or, for a null one, a clock that shifts nothing) with
        /// <paramref name="arrivalTurn"/>. Pure.</summary>
        internal static LaunchCutClock WithArrivalTurn(LaunchCutClock clock, LaunchSideTurn arrivalTurn)
            => new LaunchCutClock(clock?.cutEnds ?? new double[0], clock?.cutLengths ?? new double[0],
                clock?.EndUT ?? double.NegativeInfinity)
            {
                InertialConicBody = clock?.InertialConicBody,
                Turn = clock?.Turn,
                FirstLegTurn = clock?.FirstLegTurn,
                ArrivalTurn = arrivalTurn,
                ArrivalCut = clock?.ArrivalCut,
            };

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
        /// time cut before it (a wait added at a launch moon is a cut of negative length), 0 before the first cut and from <see cref="EndUT"/> on,
        /// but for <see cref="ArrivalCut"/>. Pure.
        /// </summary>
        internal double ShiftAt(double recordedUT)
        {
            // The negated comparison also refuses a NaN time.
            if (!(recordedUT < EndUT))
                return ArrivalCut != null ? ArrivalCut.ShiftAt(recordedUT) : 0.0;
            double removed = 0.0;
            for (int i = 0; i < cutEnds.Length; i++)
                if (cutEnds[i] <= recordedUT)
                    removed += cutLengths[i];
            return removed == 0.0 ? 0.0 : -removed;
        }
    }
}
