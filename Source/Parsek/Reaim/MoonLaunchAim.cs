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
        private readonly MoonBends bends;
        // By the number of the bend, each with the burn and the step at the moon's edge it costs.
        private readonly OrbitSegment[] coasts;
        private readonly MoonBend.Aim[] aims;

        internal AimedMoonExit(
            in TrajectoryMath.BoundaryFrame.BodyRotation planet, string moonName, double moonSideDegrees,
            MoonBends bends, OrbitSegment[] coasts, MoonBend.Aim[] aims)
        {
            this.planet = planet;
            this.moonName = moonName;
            this.moonSideDegrees = moonSideDegrees;
            this.bends = bends;
            this.coasts = coasts;
            this.aims = aims;
        }

        /// <summary>How much further than the path past the planet the part at the moon is turned: nothing from
        /// an orbit, the difference to the moon's own ground from there.</summary>
        internal double MoonSideDegrees => moonSideDegrees;

        internal MoonBend.Aim AimOf(int bend) => aims[bend];

        /// <summary>The orbits of recording <paramref name="recordingId"/> as this launch flies them before the
        /// window's own turn. A predicted fall to the ground of <paramref name="groundTailBody"/>
        /// (<see cref="OrbitArrivalTurn.GroundTailBody"/>) stays as recorded: the playback turns it with that
        /// ground. Pure.</summary>
        internal IReadOnlyList<OrbitSegment> Segments(
            string recordingId, IReadOnlyList<OrbitSegment> recorded, string groundTailBody = null)
        {
            return TurnAtMoon(bends.TryGetBendsOf(recordingId, out MoonBends.Drawn drawn)
                ? AimedCoast.Replace(recorded, CoastsOf(drawn), drawn.StartUT, drawn.EndUT) : recorded, groundTailBody);
        }

        /// <summary>The sections with their orbits and samples there; the recorded list itself when nothing of it
        /// changes. Pure.</summary>
        internal List<TrackSection> Sections(string recordingId, List<TrackSection> recorded)
        {
            List<TrackSection> result = recorded;
            if (bends.TryGetBendsOf(recordingId, out MoonBends.Drawn drawn))
                result = AimedCoast.Replace(recorded, CoastsOf(drawn), planet) ?? recorded;
            if (moonSideDegrees == 0.0 || result == null)
                return result;
            for (int i = 0; i < result.Count; i++)
            {
                TrackSection section = result[i];
                if (section.checkpoints == null || !section.checkpoints.Exists(IsAtMoon))
                    continue;
                if (ReferenceEquals(result, recorded))
                    result = new List<TrackSection>(recorded);
                section.checkpoints = new List<OrbitSegment>(TurnAtMoon(section.checkpoints, null));
                result[i] = section;
            }
            return result;
        }

        /// <summary>The same for the samples outside sections. Pure.</summary>
        internal List<TrajectoryPoint> Points(string recordingId, List<TrajectoryPoint> recorded)
            => bends.TryGetBendsOf(recordingId, out MoonBends.Drawn drawn)
                ? AimedCoast.Replace(recorded, CoastsOf(drawn), planet) ?? recorded : recorded;

        private List<OrbitSegment> CoastsOf(MoonBends.Drawn drawn)
        {
            var own = new List<OrbitSegment>(drawn.Bends.Count);
            foreach (int b in drawn.Bends)
                own.Add(coasts[b]);
            return own;
        }

        private bool IsAtMoon(OrbitSegment s) => string.Equals(s.bodyName, moonName, StringComparison.Ordinal);

        private IReadOnlyList<OrbitSegment> TurnAtMoon(IReadOnlyList<OrbitSegment> segments, string groundTailBody)
        {
            if (moonSideDegrees == 0.0 || segments == null)
                return segments;
            var turned = new List<OrbitSegment>(segments.Count);
            for (int i = 0; i < segments.Count; i++)
                turned.Add(IsAtMoon(segments[i])
                        && (groundTailBody == null || !OrbitArrivalTurn.IsGroundTailSegment(segments[i], groundTailBody))
                    ? ReaimSegmentAssembler.TurnLaunchConic(segments[i], moonSideDegrees, null) : segments[i]);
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
            return "moonSide=" + moonSideDegrees.ToString("F2", ic) + "deg " + string.Join("; ", parts);
        }
    }

    /// <summary>
    /// The launches of a flight that starts at a moon no turn carries along: its orbit is stretched, so it runs
    /// ahead and behind and stands nearer or further, or tilted over ground a tilted turn would move. The path
    /// past the planet then turns about the planet's pole, as from a round moon, by the angle the way to the
    /// other planet asks for, and each ship changes its course once on the way from the moon's edge to it
    /// (<see cref="MoonBend"/>, rules file section 16). The time the ship leaves is no longer given by the turn:
    /// it is the one, nearest the window's best day, at which that course change costs least.
    /// Pure: the solve itself is a delegate.
    /// </summary>
    internal sealed class MoonLaunchAim
    {
        private const int MaxRounds = 6;
        private const double SettledSeconds = 1.0;
        private const int SamplesPerTurn = 48;
        private const int MaxSamples = 1440;
        /// <summary>What a course change may cost, as a share of the ship's speed at the planet's edge: about 45
        /// degrees. A window has no other launch, and the one it stands in for leaves the moon where the moon is
        /// not, so this is far above what a flight to a moon may pay (<see cref="MoonBends.BurnLimitFor"/>).</summary>
        internal const double MaxBurnShare = 0.75;
        /// <summary>The step at the moon's edge, as a share of the ship's speed there: 60 degrees. From Bop to
        /// Dres it reaches 0.87, which is Bop's own stretched orbit.</summary>
        internal const double MaxEdgeStep = 1.0;

        // A path this many planet radii out is clear of the planet and of any air.
        private const double ClearRadii = 2.0;

        internal const string ReasonTooDear = "launch-aim-too-dear";

        private readonly TwoBodyOrbit moon;
        private readonly TrajectoryMath.BoundaryFrame.BodyRotation planet;
        private readonly string moonName;
        private readonly double lapSeconds;
        // The signed day of the moon whose ground the flight touches, else NaN.
        private readonly double groundDaySeconds;
        private readonly double exitUT;
        /// <summary>The coasts that are aimed for each launch.</summary>
        internal readonly MoonBends Bends;

        /// <summary>The part of <paramref name="drawn"/>, a window's orbits of recording
        /// <paramref name="recordingId"/>, that is aimed again; null for none. Pure.</summary>
        internal List<OrbitSegment> AimedPartOf(string recordingId, IReadOnlyList<OrbitSegment> drawn)
        {
            if (drawn == null || recordingId == null || !Bends.TryGetBendsOf(recordingId, out MoonBends.Drawn own))
                return null;
            List<OrbitSegment> part = null;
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
            double lapSeconds, double groundDaySeconds, double exitUT, MoonBends bends)
        {
            this.moon = moon;
            this.planet = planet;
            this.moonName = moonName;
            this.lapSeconds = lapSeconds;
            this.groundDaySeconds = groundDaySeconds;
            this.exitUT = exitUT;
            Bends = bends;
        }

        /// <summary>
        /// Reads what is aimed for a flight that leaves <paramref name="moonName"/> at
        /// <paramref name="moonExitUT"/> and the planet's space at <paramref name="planetExitUT"/>, or null with
        /// <paramref name="reason"/>. <paramref name="pieces"/> is every recording the flight draws. Pure.
        /// </summary>
        internal static MoonLaunchAim TryRead(
            string moonName, in StationLiveOrbit moonOrbit, in TrajectoryMath.BoundaryFrame.BodyRotation planet,
            double moonGravParameter, double moonReachMeters, double lapSeconds, double groundDaySeconds,
            double moonExitUT, double planetExitUT, OrbitSegment atPlanetExit,
            IReadOnlyList<MoonTrip.Piece> pieces, out string reason)
        {
            if (!moonOrbit.Found || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    moonOrbit.Elements, moonOrbit.BodyGravParameter, out TwoBodyOrbit moon)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    atPlanetExit, moonOrbit.BodyGravParameter, out TwoBodyOrbit leaving))
            {
                reason = "the moon's orbit or the ship's does not propagate";
                return null;
            }
            var trip = new MoonTrip
            {
                MoonName = moonName,
                PlanetName = planet.BodyName,
                ShipCrossings = MoonTrip.CrossingsBetween(moonName, planet.BodyName, planetExitUT, pieces),
            };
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
                _ => moonGravParameter, moonReachMeters, new MoonBends.Limits(MaxBurnShare * exitVelocity.magnitude, MaxEdgeStep), PlaceOnLap, out reason,
                ClearRadii * planet.Radius);
            return bends == null ? null
                : new MoonLaunchAim(moon, planet, moonName, lapSeconds, groundDaySeconds, moonExitUT, bends);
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
            MoonTurnAnswer answer = solveAt(wholeDepartureUT);
            for (int round = 0; round < MaxRounds && Turns(answer); round++)
            {
                // Never further than half a lap from the best day: the cadence keeps room for that much
                // (MoonLaunchTiming.SpreadOf), and two launches further apart from theirs would overlap.
                double from = -offBestSeconds - 0.5 * lapSeconds, to = from + lapSeconds;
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
            double turns = double.IsNaN(groundDaySeconds)
                ? 1.0 : Math.Max(1.0, Math.Abs(lapSeconds / groundDaySeconds - 1.0));
            int samples = (int)Math.Min(MaxSamples, Math.Ceiling(SamplesPerTurn * turns * ((to - from) / lapSeconds)));
            samples = Math.Max(samples, 8);
            double step = (to - from) / samples, best = double.NaN, least = double.PositiveInfinity;
            void Try(double at)
            {
                double cost = Cost(psiDeg, wholeShift, at);
                if (cost < least)
                {
                    least = cost;
                    best = at;
                }
            }
            for (int i = 0; i <= samples; i++)
                Try(from + i * step);
            for (; !double.IsNaN(best) && step > 0.25 * SettledSeconds; step *= 0.5)
            {
                double middle = best;
                Try(Math.Max(from, middle - 0.5 * step));
                Try(Math.Min(to, middle + 0.5 * step));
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
            return cost;
        }

        private AimedMoonExit Aim(double psiDeg, double wholeShift, double shift)
        {
            var aims = new MoonBend.Aim[Bends.All.Count];
            var coasts = new OrbitSegment[aims.Length];
            for (int i = 0; i < aims.Length; i++)
                if (!TryAim(i, psiDeg, wholeShift, shift, out aims[i])
                    || !Bends.All[i].TryWriteSegment(aims[i], planet.BodyName, out coasts[i]))
                    return null;
            return new AimedMoonExit(planet, moonName,
                double.IsNaN(groundDaySeconds) ? 0.0 : MoonSideDegrees(psiDeg, wholeShift + shift) - psiDeg,
                Bends, coasts, aims);
        }

        private bool TryAim(int bend, double psiDeg, double wholeShift, double shift, out MoonBend.Aim aim)
        {
            // The shift is counted from a whole orbit of the moon, which finds it where it was recorded.
            moon.GetStateAtUT(Bends.All[bend].CrossingUT + shift, out Vector3d position, out Vector3d velocity);
            return Bends.All[bend].TryAim(psiDeg * Math.PI / 180.0,
                    MoonSideDegrees(psiDeg, wholeShift + shift) * Math.PI / 180.0, position, velocity, out aim)
                && Bends.Limit.Allow(aim);
        }

        private double MoonSideDegrees(double psiDeg, double launchShift)
            => double.IsNaN(groundDaySeconds) ? psiDeg : 360.0 * (launchShift / groundDaySeconds % 1.0);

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
        }

        public override string ToString() => Bends.ToString();
    }
}
