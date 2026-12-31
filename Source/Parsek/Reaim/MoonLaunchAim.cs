using System;
using System.Collections.Generic;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>What one launch flies in place of the recorded coasts between its moon and the planet's edge,
    /// worked out as if the path past the planet stood still: the window turns the result with the rest.</summary>
    internal sealed class AimedMoonExit
    {
        private readonly TrajectoryMath.BoundaryFrame.BodyRotation planet;
        private readonly string moonName;
        private readonly double moonSideDegrees;
        // What was flown round the moon turns by this and then with the path; the pole's turn by moonSideDegrees for null.
        private readonly TrajectoryMath.AxisTurn? moonSide;
        // Set on a flight that is aimed between two stations (AimedLeg): everything round the planet, the coasts with it.
        private readonly TrajectoryMath.AxisTurn? planetSide;
        private readonly MoonBends bends;
        // By the number of the bend, each with the burn and the step at the moon's edge it costs.
        private readonly OrbitSegment[] coasts;
        private readonly MoonBend.Aim[] aims;

        /// <summary>On a flight that starts at a moon of this moon: what it flies between the two, worked out as if
        /// the path past this moon stood still. Null on every other.</summary>
        internal AimedMoonExit Inner { get; }

        internal AimedMoonExit(
            in TrajectoryMath.BoundaryFrame.BodyRotation planet, string moonName, double moonSideDegrees,
            MoonBends bends, OrbitSegment[] coasts, MoonBend.Aim[] aims, AimedMoonExit inner = null,
            TrajectoryMath.AxisTurn? atTheMoon = null, double pathDegrees = 0.0, TrajectoryMath.AxisTurn? atThePlanet = null)
        {
            planetSide = atThePlanet;
            Inner = inner;
            AtTheMoon = atTheMoon;
            if (atTheMoon.HasValue)
                moonSide = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), -pathDegrees).After(atTheMoon.Value);
            this.planet = planet;
            this.moonName = moonName;
            this.moonSideDegrees = moonSideDegrees;
            this.bends = bends;
            this.coasts = coasts;
            this.aims = aims;
        }

        /// <summary>How much further than the path past the planet what was flown round
        /// <paramref name="bodyName"/> is turned: nothing at a moon left from an orbit, the difference to the moon's
        /// own ground from there. Pure.</summary>
        internal double ExtraDegreesOn(string bodyName)
            => (IsAtMoon(bodyName) ? moonSideDegrees : 0.0) + (Inner?.ExtraDegreesOn(bodyName) ?? 0.0);

        /// <summary>All of the turn, the path's included, of what was flown round a moon whose station goes round on a tilted
        /// orbit; null on every other flight.</summary>
        internal TrajectoryMath.AxisTurn? AtTheMoon { get; }

        /// <summary>The same on <paramref name="bodyName"/>, for one aimed between two stations also at the planet; null on
        /// another body. Pure.</summary>
        internal TrajectoryMath.AxisTurn? WholeTurnOn(string bodyName)
            => IsAtMoon(bodyName) ? AtTheMoon : planetSide.HasValue && string.Equals(bodyName, planet.BodyName, StringComparison.Ordinal) ? planetSide : null;

        internal MoonBend.Aim AimOf(int bend) => aims[bend];

        /// <summary>The orbits of recording <paramref name="recordingId"/> as this launch flies them before the
        /// window's own turn. A predicted fall to the ground of <paramref name="groundTailBody"/>
        /// (<see cref="OrbitArrivalTurn.GroundTailBody"/>) stays as recorded: the playback turns it with that
        /// ground. Pure.</summary>
        internal IReadOnlyList<OrbitSegment> Segments(
            string recordingId, IReadOnlyList<OrbitSegment> recorded, string groundTailBody = null)
        {
            if (Inner != null)
                recorded = Inner.Segments(recordingId, recorded, groundTailBody);
            return TurnSides(bends.TryGetBendsOf(recordingId, out MoonBends.Drawn drawn)
                ? AimedCoast.Replace(recorded, CoastsOf(drawn), drawn.StartUT, drawn.EndUT) : recorded, groundTailBody);
        }

        /// <summary>The sections with their orbits and samples there; the recorded list itself when nothing of it
        /// changes. Pure.</summary>
        internal List<TrackSection> Sections(string recordingId, List<TrackSection> recorded)
        {
            if (Inner != null)
                recorded = Inner.Sections(recordingId, recorded);
            List<TrackSection> result = recorded;
            if (bends.TryGetBendsOf(recordingId, out MoonBends.Drawn drawn))
                result = AimedCoast.Replace(recorded, CoastsOf(drawn), planet) ?? recorded;
            if (!TurnsSides || result == null)
                return result;
            for (int i = 0; i < result.Count; i++)
            {
                TrackSection section = result[i];
                if (section.checkpoints == null || !section.checkpoints.Exists(Turns))
                    continue;
                if (ReferenceEquals(result, recorded))
                    result = new List<TrackSection>(recorded);
                section = section.WithLaunchOrbits(new List<OrbitSegment>(TurnSides(section.checkpoints, null)));
                result[i] = section;
            }
            return result;
        }

        /// <summary>The same for the samples outside sections. Pure.</summary>
        internal List<TrajectoryPoint> Points(string recordingId, List<TrajectoryPoint> recorded)
        {
            if (Inner != null)
                recorded = Inner.Points(recordingId, recorded);
            return bends.TryGetBendsOf(recordingId, out MoonBends.Drawn drawn)
                ? AimedCoast.Replace(recorded, CoastsOf(drawn), planet) ?? recorded : recorded;
        }

        private List<OrbitSegment> CoastsOf(MoonBends.Drawn drawn)
        {
            var own = new List<OrbitSegment>(drawn.Bends.Count);
            foreach (int b in drawn.Bends)
                own.Add(coasts[b]);
            return own;
        }

        private bool TurnsSides => moonSideDegrees != 0.0 || moonSide.HasValue;

        private bool Turns(OrbitSegment s) => IsAtMoon(s.bodyName) || WholeTurnOn(s.bodyName).HasValue;

        // Round the moon, or round the moon of it the flight starts at.
        private bool IsAtMoon(string bodyName)
            => string.Equals(bodyName, moonName, StringComparison.Ordinal) || (Inner != null && Inner.IsAtMoon(bodyName));

        private IReadOnlyList<OrbitSegment> TurnSides(IReadOnlyList<OrbitSegment> segments, string groundTailBody)
        {
            if (!TurnsSides || segments == null)
                return segments;
            var turned = new List<OrbitSegment>(segments.Count);
            for (int i = 0; i < segments.Count; i++)
                turned.Add(Turns(segments[i])
                        && (groundTailBody == null || !OrbitArrivalTurn.IsGroundTailSegment(segments[i], groundTailBody))
                    ? (IsAtMoon(segments[i].bodyName) ? moonSide : planetSide)?.Turn(segments[i]) ?? ReaimSegmentAssembler.TurnLaunchConic(segments[i], moonSideDegrees, null)
                    : segments[i]);
            return turned;
        }

        /// <summary>What the coasts cost, for the window's log line. Pure.</summary>
        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            var parts = new string[aims.Length];
            for (int i = 0; i < parts.Length; i++)
                parts[i] = (bends.All[i].Arrives ? "to" : "from") + " ship=" + bends.All[i].Ship.ToString(ic)
                    + " ut=" + bends.All[i].StartUT.ToString("F1", ic) + "-" + bends.All[i].EndUT.ToString("F1", ic)
                    + " burn=" + AimOf(i).BurnMetersPerSecond.ToString("F1", ic) + "m/s edgeStep=" + AimOf(i).EdgeStep.ToString("F2", ic);
            return "moonSide=" + (AtTheMoon.HasValue ? "tilted" : moonSideDegrees.ToString("F2", ic) + "deg") + " " + string.Join("; ", parts)
                + (Inner == null ? string.Empty : " | " + Inner.moonName + " round " + moonName + ": " + Inner.Describe());
        }
    }

    /// <summary>
    /// The launches of a flight that starts at a moon no turn carries along: its orbit is stretched, so it runs
    /// ahead and behind and stands nearer or further, or tilted over ground a tilted turn would move. The path
    /// past the planet then turns about the planet's pole, as from a round moon, by the angle the way to the
    /// other planet asks for, and each ship changes its course once on the way from the moon's edge to it
    /// (<see cref="MoonBend"/>, rules file section 16). The time the ship leaves is no longer given by the turn:
    /// it is the one, nearest the window's best day, at which that course change costs least.
    /// <para>From a moon of a moon (<see cref="Around"/>) both ways out are aimed. What was flown round the outer one
    /// is turned with where the inner one stands, as if that were the outer one's ground, and the launch time is the
    /// cheapest for both course changes.</para>
    /// Pure: the solve itself is a delegate.
    /// </summary>
    internal sealed class MoonLaunchAim
    {
        private const int MaxRounds = 6;
        private const double SettledSeconds = 1.0;
        private const int SamplesPerTurn = 48;
        private const int MaxSamples = 1440;
        // The way out of the moon turns with the station; a third of its lap suits at most.
        private const int SamplesPerStationLap = 16;
        /// <summary>What a course change may cost, as a share of the ship's speed at the planet's edge: about 45
        /// degrees. A window has no other launch, and the one it stands in for leaves the moon where the moon is
        /// not, so this is far above what a flight to a moon may pay (<see cref="MoonBends.BurnLimitFor"/>).</summary>
        internal const double MaxBurnShare = 0.75;
        /// <summary>The step at the moon's edge, as a share of the ship's speed there: 60 degrees. From Bop to
        /// Dres it reaches 0.87, which is Bop's own stretched orbit.</summary>
        internal const double MaxEdgeStep = 1.0;
        /// <summary>The same for a ship that leaves a station on a tilted orbit, or on whole laps of a stretched one. The first
        /// leads it out of the moon's space in that orbit's plane only and the second in the recorded direction only: any turn
        /// there, for the launch in its place would jump by the planet's whole sphere.</summary>
        private const double AnyEdgeStep = 3.0;

        // A path this many planet radii out is clear of the planet and of any air.
        private const double ClearRadii = 2.0;

        internal const string ReasonTooDear = "launch-aim-too-dear";

        private readonly TwoBodyOrbit moon;
        private readonly TrajectoryMath.BoundaryFrame.BodyRotation planet;
        private readonly string moonName;
        private readonly double lapSeconds;
        // The signed day of the moon whose ground the flight touches, else NaN.
        private readonly double groundDaySeconds;
        // The station round the moon the flight leaves, else null.
        private readonly LaunchStation station;
        private readonly double exitUT;
        /// <summary>The coasts that are aimed for each launch.</summary>
        internal readonly MoonBends Bends;

        internal string MoonName => moonName;

        /// <summary>The way out of the moon of this moon the flight starts at; null on every other.</summary>
        internal MoonLaunchAim Inner { get; private set; }

        /// <summary>This aim with the way out of the moon the flight starts at inside it: its
        /// <c>groundDaySeconds</c> is that moon's lap, negative on one that goes round backwards.</summary>
        internal MoonLaunchAim Around(MoonLaunchAim inner)
        {
            Inner = inner;
            return this;
        }

        /// <summary>The part of <paramref name="drawn"/>, a window's orbits of recording
        /// <paramref name="recordingId"/>, that is aimed again; null for none. Pure.</summary>
        internal List<OrbitSegment> AimedPartOf(string recordingId, IReadOnlyList<OrbitSegment> drawn)
        {
            List<OrbitSegment> part = Inner?.AimedPartOf(recordingId, drawn);
            if (drawn == null || recordingId == null || !Bends.TryGetBendsOf(recordingId, out MoonBends.Drawn own))
                return part;
            for (int i = 0; i < drawn.Count; i++)
                foreach (int b in own.Bends)
                    if (drawn[i].startUT < Bends.All[b].EndUT && drawn[i].endUT > Bends.All[b].StartUT
                        && string.Equals(drawn[i].bodyName, planet.BodyName, StringComparison.Ordinal))
                    {
                        (part = part ?? new List<OrbitSegment>()).Add(drawn[i]);
                        break;
                    }
            return part;
        }

        private MoonLaunchAim(
            in TwoBodyOrbit moon, in TrajectoryMath.BoundaryFrame.BodyRotation planet, string moonName,
            double lapSeconds, double groundDaySeconds, LaunchStation station, double exitUT, MoonBends bends)
        {
            this.moon = moon;
            this.planet = planet;
            this.moonName = moonName;
            this.lapSeconds = lapSeconds;
            this.groundDaySeconds = groundDaySeconds;
            this.station = station;
            this.exitUT = exitUT;
            Bends = bends;
        }

        /// <summary>
        /// Reads what is aimed for a flight that leaves <paramref name="moonName"/> at
        /// <paramref name="moonExitUT"/> and the planet's space at <paramref name="planetExitUT"/>, or null with
        /// <paramref name="reason"/>. Another ship may leave the moon later, up to <paramref name="lastCrossingUT"/>.
        /// <paramref name="pieces"/> is every recording the flight draws, <paramref name="moonOfTheMoon"/> as in
        /// <see cref="MoonTrip.ReadNear"/>. What was flown round the moon of <paramref name="station"/>
        /// turns with that, about its own orbit when it is tilted. Pure.
        /// </summary>
        internal static MoonLaunchAim TryRead(
            string moonName, in StationLiveOrbit moonOrbit, in TrajectoryMath.BoundaryFrame.BodyRotation planet,
            double moonGravParameter, double moonReachMeters, double lapSeconds, double groundDaySeconds,
            double moonExitUT, double planetExitUT, OrbitSegment atPlanetExit, double lastCrossingUT,
            IReadOnlyList<MoonTrip.Piece> pieces, out string reason, string moonOfTheMoon = null, LaunchStation station = null)
        {
            if (!moonOrbit.Found || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    moonOrbit.Elements, moonOrbit.BodyGravParameter, out TwoBodyOrbit moon)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    atPlanetExit, moonOrbit.BodyGravParameter, out TwoBodyOrbit leaving))
            {
                reason = "the moon's orbit or the ship's does not propagate";
                return null;
            }
            MoonTrip trip = MoonTrip.ReadNear(pieces, planet.BodyName, moonName, lastCrossingUT, moonOfTheMoon);
            leaving.GetStateAtUT(planetExitUT, out _, out Vector3d exitVelocity);
            TwoBodyOrbit path = moon;
            path.GetStateAtUT(moonExitUT, out Vector3d recorded, out _);
            double azimuth = Math.Atan2(recorded.y, recorded.x);
            void PlaceOnLap(double crossingUT, double share, out Vector3d position, out Vector3d velocity, out double turn)
            {
                path.GetStateAtUT(moonExitUT + share * lapSeconds, out Vector3d at, out _);
                turn = Math.Atan2(at.y, at.x) - azimuth;
                path.GetStateAtUT(crossingUT + share * lapSeconds, out position, out velocity);
            }
            MoonBends bends = MoonBends.TryRead(trip, pieces, moonOrbit.BodyGravParameter,
                _ => moonGravParameter, moonReachMeters, new MoonBend.Limits(MaxBurnShare * exitVelocity.magnitude, station != null && (station.WholeLapsOnly || station.Axis != null) ? AnyEdgeStep : MaxEdgeStep), PlaceOnLap, out reason,
                ClearRadii * planet.Radius);
            return bends == null ? null
                : new MoonLaunchAim(moon, planet, moonName, lapSeconds, groundDaySeconds, station, moonExitUT, bends);
        }

        /// <summary>
        /// The launch of one window. <paramref name="wholeDepartureUT"/> is its planet departure on a whole moon
        /// orbit, <paramref name="offBestSeconds"/> from the best day and <paramref name="wholeShiftSeconds"/>
        /// after the recorded one. Turn and launch time are fed to each other until they settle; the turn of the
        /// last launch time is the one flown, so what is left of the two never shows. Pure.
        /// </summary>
        internal MoonWindowTurn Settle(
            double wholeDepartureUT, double offBestSeconds, double wholeShiftSeconds, Func<double, MoonTurnAnswer> solveAt)
        {
            double shift = 0.0;
            // Where an inner moon stands right comes round in steps; half a lap of it more either way always holds one
            // on each side of the turn, and is within MoonOrbits.SpreadSeconds.
            double reach = 0.5 * (Inner == null ? lapSeconds : lapSeconds + Inner.lapSeconds);
            MoonTurnAnswer answer = solveAt(wholeDepartureUT);
            for (int round = 0; round < MaxRounds && Turns(answer); round++)
            {
                // Never further than that from the best day: the cadence keeps room for that much
                // (MoonLaunchTiming.SpreadOf), and two launches further apart from theirs would overlap.
                double from = -offBestSeconds - reach, to = -offBestSeconds + reach;
                // Two times on the lap may cost the same: after the first rounds the search stays by the one it is on.
                if (round >= 2)
                {
                    from = Math.Max(from, shift - lapSeconds / 24.0);
                    to = Math.Min(to, shift + lapSeconds / 24.0);
                }
                double next = Cheapest(answer.PsiDeg, wholeShiftSeconds, from, to);
                if (double.IsNaN(next))
                    break;
                bool settled = Math.Abs(next - shift) < SettledSeconds;
                if (!settled)
                    answer = solveAt(wholeDepartureUT + (shift = next));
                if (settled)
                    break;
            }
            if (!Turns(answer))
                return new MoonWindowTurn { Decline = answer.Decline ?? MoonWindowTurn.ReasonNotSettled, Detail = answer.Detail };
            AimedMoonExit exit = Aim(answer.PsiDeg, wholeShiftSeconds, shift);
            return exit == null
                ? new MoonWindowTurn { Decline = ReasonTooDear }
                : new MoonWindowTurn { TurnDegrees = answer.PsiDeg, ShiftSeconds = shift, Exit = exit };
        }

        private static bool Turns(in MoonTurnAnswer a)
            => a.Decline == null && !double.IsNaN(a.PsiDeg) && !double.IsInfinity(a.PsiDeg);

        // The cheapest launch time from one shift to another; NaN when the ships can be aimed at none.
        private double Cheapest(double psiDeg, double wholeShift, double from, double to)
        {
            if (station != null && station.WholeLapsOnly)
                return CheapestLap(psiDeg, wholeShift, from, to);
            double underIt = station?.LapSeconds ?? groundDaySeconds;
            double turns = double.IsNaN(underIt) ? 1.0 : Math.Max(1.0, Math.Abs(lapSeconds / underIt - 1.0));
            int samples = station != null ? (int)Math.Ceiling(SamplesPerStationLap * turns * ((to - from) / lapSeconds))
                : (int)Math.Min(MaxSamples, Math.Ceiling(SamplesPerTurn * turns * ((to - from) / lapSeconds)));
            samples = Math.Max(samples, 8);
            double step = (to - from) / samples;
            var costs = new double[samples + 1];
            for (int i = 0; i <= samples; i++)
                costs[i] = Cost(psiDeg, wholeShift, from + i * step);
            // Where something under the ship turns fast the times that suit are narrower than a step, so the cheapest
            // sample need not lie by the cheapest time: every one no dearer than its neighbours is followed down.
            double best = double.NaN, bestCost = double.PositiveInfinity;
            for (int i = 0; i <= samples; i++)
            {
                if (double.IsInfinity(costs[i]) || (i > 0 && costs[i - 1] < costs[i]) || (i < samples && costs[i + 1] < costs[i]))
                    continue;
                double at = from + i * step, cost = costs[i];
                for (double half = 0.5 * step; half > 0.125 * SettledSeconds; half *= 0.5)
                {
                    double middle = at;
                    foreach (double next in new[] { Math.Max(from, middle - half), Math.Min(to, middle + half) })
                    {
                        double there = Cost(psiDeg, wholeShift, next);
                        if (there < cost)
                        {
                            cost = there;
                            at = next;
                        }
                    }
                }
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = at;
                }
            }
            return best;
        }

        // The same for a station the flight leaves on whole laps only.
        private double CheapestLap(double psiDeg, double wholeShift, double from, double to)
        {
            double best = double.NaN, bestCost = double.PositiveInfinity;
            double first = station.LateSeconds - wholeShift;
            for (double k = Math.Ceiling((from - first) / station.LapSeconds); first + k * station.LapSeconds <= to; k++)
            {
                double cost = Cost(psiDeg, wholeShift, first + k * station.LapSeconds);
                if (!(cost < bestCost))
                    continue;
                bestCost = cost;
                best = first + k * station.LapSeconds;
            }
            return best;
        }

        // All the steps in the ships' velocities together (m/s).
        private double Cost(double psiDeg, double wholeShift, double shift)
        {
            double cost = 0.0;
            for (int i = 0; i < Bends.All.Count; i++)
            {
                if (!TryAim(i, psiDeg, wholeShift, shift, out MoonBend.Aim aim))
                    return double.PositiveInfinity;
                cost += aim.BurnMetersPerSecond + aim.EdgeStep * Bends.All[i].EdgeSpeed;
            }
            return Inner == null ? cost
                : cost + Inner.Cost(MoonSideDegrees(psiDeg, wholeShift + shift), wholeShift, shift);
        }

        private AimedMoonExit Aim(double psiDeg, double wholeShift, double shift)
        {
            AimedMoonExit inner = Inner?.Aim(MoonSideDegrees(psiDeg, wholeShift + shift), wholeShift, shift);
            if (Inner != null && inner == null)
                return null;
            var aims = new MoonBend.Aim[Bends.All.Count];
            var coasts = new OrbitSegment[aims.Length];
            for (int i = 0; i < aims.Length; i++)
                if (!TryAim(i, psiDeg, wholeShift, shift, out aims[i])
                    || !Bends.All[i].TryWriteSegment(aims[i], planet.BodyName, out coasts[i]))
                    return null;
            double side = MoonSideDegrees(psiDeg, wholeShift + shift);
            if (station?.Axis != null)
                return new AimedMoonExit(planet, moonName, 0.0, Bends, coasts, aims, inner,
                    station.Axis.Turn(side, moonName), psiDeg);
            return new AimedMoonExit(planet, moonName,
                station == null && double.IsNaN(groundDaySeconds) ? 0.0 : OrbitArrivalTurn.Wrap180(side - psiDeg),
                Bends, coasts, aims, inner);
        }

        private bool TryAim(int bend, double psiDeg, double wholeShift, double shift, out MoonBend.Aim aim)
        {
            // The shift is counted from a whole orbit of the moon, which finds it where it was recorded; round an
            // inner moon it is a whole orbit of that one, and this one is past its place by what is left over.
            double past = Inner == null ? 0.0 : Math.IEEERemainder(wholeShift, lapSeconds);
            moon.GetStateAtUT(Bends.All[bend].CrossingUT + past + shift, out Vector3d position, out Vector3d velocity);
            // A tilted station turns the part at the moon about the normal of its own orbit, and about the pole not at all.
            double side = MoonSideDegrees(psiDeg, wholeShift + shift);
            LaunchTurnAxis axis = station?.Axis;
            return Bends.All[bend].TryAim(psiDeg * Math.PI / 180.0, axis != null ? 0.0 : side * Math.PI / 180.0, position, velocity, out aim,
                    tilt: axis != null ? TrajectoryMath.AxisTurn.About(axis.Normal, side) : (TrajectoryMath.AxisTurn?)null)
                && Bends.Limit.Allow(aim);
        }

        private double MoonSideDegrees(double psiDeg, double launchShift)
            => station != null ? station.DegreesSince(launchShift)
                : double.IsNaN(groundDaySeconds) ? psiDeg : 360.0 * (launchShift / groundDaySeconds % 1.0);

        /// <summary>Everything a window's answer depends on beside the transfer member's own orbits.</summary>
        internal IEnumerable<double> DigestValues()
        {
            yield return lapSeconds;
            yield return groundDaySeconds;
            yield return exitUT;
            yield return Bends.Limit.BurnMetersPerSecond;
            yield return Bends.Limit.EdgeStep;
            foreach (MoonBend b in Bends.All)
            {
                yield return b.StartUT;
                yield return b.EndUT;
                yield return b.EdgeSpeed;
                yield return b.DearestBurn;
            }
            if (Inner != null)
                foreach (double value in Inner.DigestValues())
                    yield return value;
        }

        public override string ToString()
            => Inner == null ? Bends.ToString() : Bends + " | " + Inner.moonName + " round " + moonName + ": " + Inner;
    }
}
