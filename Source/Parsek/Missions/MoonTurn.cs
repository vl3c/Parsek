using System;
using System.Collections.Generic;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>Reads where a body is on its own orbit. Apart from <see cref="IBodyInfo"/> so that a
    /// test's bodies need not know it: without it no flight is turned to a moon.</summary>
    internal interface IMoonOrbitSource
    {
        /// <summary>The body's orbit about its parent, KSP-native elements; not found for the star
        /// and for an unknown body.</summary>
        StationLiveOrbit ReadBodyOrbit(string bodyName);
    }

    // The launches of a flight between a planet and one of its moons, flown whole and turned about the
    // planet's axis to where the moon is now (rules file section 6, plan-route-catch-up-hop.md section 10).
    //
    // From or to the planet's ground the path turns with the planet, as a flight to a station that passes
    // overhead does (StationOverhead). It fits whenever the moon stands over the launch site as recorded:
    // a launch d later turns the path by the angle the planet turns in d, and the moon is on that path
    // when it has gone round by the same angle, whole turns aside. Kerbin and the Mun: every 25,504 s,
    // each time 66 degrees further on. A flight that touches nothing of the planet has only the moon to
    // fit: the path turns by the angle the moon has gone round, whenever it leaves.
    //
    // Every ground keeps its places: the planet's because the path turns with it, the moon's because
    // a moon that always shows the planet the same side turns by the same angle as the path.
    //
    // Only a moon on a round orbit over the equator is on the turned path every time. On any other the
    // path misses it, so each launch is asked how far off the moon is whenever the flight is near it;
    // a moon that is mostly out of reach declines, one that is so for long, and one that a whole lap would
    // serve better. A moon that declines is asked again with the ship aimed at it on the way
    // (MoonTurn.Bend.cs). Nothing here names a body or knows a route. Pure.
    internal sealed partial class MoonTurn : ITurnedLaunchGrid
    {
        /// <summary>How far from its place on the turned path the moon may be, as a share of the reach
        /// of its gravity. The path steps by that much where the moon's gravity begins.</summary>
        internal const double MissShareOfReach = 0.2;

        /// <summary>A path that steps by no more than this share of that reach is as good as unbroken.
        /// Where the moon is further off on some launch the ship is aimed at it instead, when it can be.</summary>
        internal const double SeamlessShareOfReach = 0.01;

        /// <summary>The smallest share of launches the moon must be in place on: a moon off the
        /// planet's equator is so twice a lap at best. Where any time is a launch time it is all of
        /// them: there a whole lap of the moon fits exactly, so nothing is gained by a looser one.</summary>
        internal const double MinUsableShare = 0.25;

        // Two periods this close are one (GhostPlaybackLogic.IsStandingMoon reads the same).
        private const double SamePeriod = GhostPlaybackLogic.StandingMoonPeriodTolerance;

        private const int ShareSamples = 90;

        /// <summary>How far ahead a turn must hold (over a hundred years of six-hour days), and how many
        /// steps it is asked at: steps that almost close on the moon's lap look good for years, then
        /// stand where the moon is out of place for as long.</summary>
        internal const double HoldsForSeconds = 1.0e9;
        private const int MaxStepsAhead = 65536;

        /// <summary>The most steps in a row the moon may be out of its place.</summary>
        internal const int MaxSilentSteps = 40;

        // One lap of the moon in quarter degrees: where in it a launch finds the moon in place.
        private const int PhaseCells = 1440;

        // How finely a launch is picked when any time is one: steps to a lap of the moon.
        private const int AnyTimeSteps = 360;
        private const double TwoPi = 2.0 * Math.PI;

        private readonly TwoBodyOrbit moon;
        private readonly double turnRate;

        /// <summary>How fast the path turns with it, on average (radians per second).</summary>
        internal double MeanTurnRate => turnRate;

        private readonly double moonRate;
        private readonly double moonSpeed;
        private readonly double[] crossingUTs;
        // Where the moon was at each of them.
        private readonly Vector3d[] recorded;

        public double PeriodSeconds { get; private set; }

        /// <summary>A launch leaves so much sooner than a whole step after the recorded one: a station the
        /// steps are read from may have got ahead since (<see cref="MoonTour.StationClock"/>).</summary>
        public double BiasSeconds { get; private set; }

        /// <summary>The moon's own day.</summary>
        internal double MoonDaySeconds { get; private set; }

        /// <summary>How far from its place on the turned path the moon may be.</summary>
        public double MissLimitMeters { get; private set; }

        /// <summary>The furthest the moon gets from its place on the turned path anywhere on its lap.</summary>
        public double FurthestMissMeters { get; private set; }

        /// <summary>The largest leftover a launch within <see cref="MissLimitMeters"/> has.</summary>
        public double ToleranceSeconds => MissLimitMeters / moonSpeed;

        /// <summary>The share of all launches the moon is in place on (0 to 1).</summary>
        public double UsableShare { get; private set; }

        /// <summary>Any time is a launch time: the flight touches nothing of the planet, or the moon
        /// stands still over its ground.</summary>
        public bool AnyTime { get; private set; }

        /// <summary>The longest run of steps the moon is out of its place on.</summary>
        internal int SilentSteps { get; private set; }

        public LoopPathTurn PathTurn { get; private set; }

        /// <summary>How long the moon takes round its planet, negative against the planet's own way round.</summary>
        internal double MeanLapSeconds => TwoPi / moonRate;

        private MoonTurn(
            in TwoBodyOrbit moon, double turnRate, double moonRate, double moonSpeed, double[] crossingUTs)
        {
            this.moonRate = moonRate;
            this.moon = moon;
            this.turnRate = turnRate;
            this.moonSpeed = moonSpeed;
            this.crossingUTs = crossingUTs;
            recorded = new Vector3d[crossingUTs.Length];
            for (int i = 0; i < recorded.Length; i++)
                moon.GetStateAtUT(crossingUTs[i], out recorded[i], out _);
        }

        /// <summary>
        /// The launches of the flight <paramref name="trip"/> between <paramref name="planet"/> and the
        /// moon on <paramref name="moonOrbit"/>, or null with <paramref name="reason"/>.
        /// <paramref name="moonSpinSeconds"/> is the moon's own day and
        /// <paramref name="moonReachMeters"/> the reach of its gravity. Pure.
        /// </summary>
        internal static MoonTurn TryBuild(
            in MoonTrip trip, in StationLiveOrbit moonOrbit, in TrajectoryMath.BoundaryFrame.BodyRotation planet,
            double moonSpinSeconds, double moonReachMeters, out string reason)
        {
            if (!moonOrbit.Found || !string.Equals(moonOrbit.Elements.bodyName, planet.BodyName, StringComparison.Ordinal))
                return Refuse("the moon's orbit is not known", out reason);
            if (!planet.Rotates || !Finite(planet.RotationPeriod) || planet.RotationPeriod == 0.0)
                return Refuse("the planet does not turn", out reason);
            double[] crossings = trip.CrossingUTs;
            if (crossings == null || crossings.Length == 0 || Array.Exists(crossings, ut => !Finite(ut))
                || !(moonReachMeters > 0.0) || !Finite(moonReachMeters))
                return Refuse("the flight's way to the moon is not known", out reason);
            if (!(moonOrbit.Elements.eccentricity < 1.0)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(moonOrbit.Elements, moonOrbit.BodyGravParameter, out TwoBodyOrbit moon)
                || !(moon.Period > 0.0))
                return Refuse("the moon's orbit does not propagate", out reason);

            moon.GetStateAtUT(crossings[0], out Vector3d position, out Vector3d velocity);
            double direction = Math.Sign(position.x * velocity.y - position.y * velocity.x);
            double moonRate = TwoPi / moon.Period * direction;
            double planetRate = TwoPi / planet.RotationPeriod, moonSpinRate = TwoPi / moonSpinSeconds;
            bool sameSide = Math.Abs(moonSpinRate - moonRate) <= SamePeriod * Math.Abs(moonRate);
            if (!sameSide && (trip.TouchesMoon || !Finite(moonSpinRate)))
                return Refuse("the moon does not always show the planet the same side", out reason);

            double turnRate = trip.TouchesPlanet ? planetRate : moonRate;
            double rate = moonRate - turnRate;
            bool anyTime = Math.Abs(rate) <= SamePeriod * Math.Abs(turnRate);
            double missLimit = MissShareOfReach * moonReachMeters;
            // A moon that all but hangs over the ground, and comes round it once in many years: it is in
            // place for whole laps on end, which launches a whole turn of it apart would let pass, and
            // then for years it is not.
            double staysInPlace = missLimit / (moonOrbit.Elements.semiMajorAxis * Math.Abs(rate));
            if (anyTime ? staysInPlace < HoldsForSeconds : staysInPlace > moon.Period)
                return Refuse("the moon hangs almost still over the planet's ground", out reason);
            var shares = new Dictionary<string, double>(StringComparer.Ordinal);
            if (!trip.TouchesPlanet)
                shares[trip.PlanetName] = turnRate / planetRate;
            if (!sameSide)
                shares[trip.MoonName] = turnRate / moonSpinRate;
            var turn = new MoonTurn(moon, turnRate, moonRate, TwoPi * moonOrbit.Elements.semiMajorAxis / moon.Period, crossings)
            {
                AnyTime = anyTime,
                PathTurn = shares.Count > 0 ? new LoopPathTurn(shares) : LoopPathTurn.WithGround,
                PeriodSeconds = anyTime ? moon.Period / AnyTimeSteps : TwoPi / Math.Abs(rate),
                MoonDaySeconds = moonSpinSeconds,
                MissLimitMeters = missLimit,
            };
            turn.UsableShare = turn.ReadUsableShare();
            // One lap of the moon later it is exactly in place again, with nothing turned.
            if (anyTime && turn.UsableShare < 1.0)
                return Refuse($"only a whole lap of the moon brings it back to its place [{turn}]", out reason);
            if (!(turn.UsableShare >= MinUsableShare) || turn.SilentSteps > MaxSilentSteps)
                return Refuse($"the moon's orbit is too tilted or stretched to turn the flight [{turn}]", out reason);
            reason = null;
            return turn;
        }

        private static MoonTurn Refuse(string why, out string reason)
        {
            reason = why;
            return null;
        }

        /// <summary>
        /// Where the moon is on a flight launched <paramref name="offsetSeconds"/> after the recorded
        /// one, at the worst of the recorded instants near it. The leftover is the distance at the
        /// moon's own speed: it has no sign, the flight cannot wait for it.
        /// </summary>
        public bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
        {
            leftoverSeconds = double.NaN;
            missMeters = double.NaN;
            if (!Finite(offsetSeconds))
                return false;
            if (tour != null && bends == null)
            {
                missMeters = tour.MissOnPath(offsetSeconds, TurnRadians(offsetSeconds));
                leftoverSeconds = missMeters / moonSpeed;
                return Finite(missMeters);
            }
            if (bends != null)
            {
                bool met = TryAim(new MoonLaunch(offsetSeconds), out MoonBend.Aim[] aimed) && (!smallSteps || HasTheSmallestCorner(offsetSeconds, aimed));
                leftoverSeconds = met ? 0.0 : double.NaN;
                missMeters = met ? 0.0 : double.PositiveInfinity;
                return true;
            }
            double angle = TurnRadians(offsetSeconds) % TwoPi;
            double c = Math.Cos(angle), s = Math.Sin(angle);
            double worst = 0.0;
            for (int i = 0; i < crossingUTs.Length; i++)
            {
                Vector3d r = recorded[i];
                moon.GetStateAtUT(crossingUTs[i] + offsetSeconds, out Vector3d now, out _);
                double dx = c * r.x - s * r.y - now.x, dy = s * r.x + c * r.y - now.y, dz = r.z - now.z;
                worst = Math.Max(worst, Math.Sqrt(dx * dx + dy * dy + dz * dz));
            }
            if (!Finite(worst))
                return false;
            missMeters = worst;
            leftoverSeconds = worst / moonSpeed;
            return true;
        }

        public double LeftoverOrNaN(double offsetSeconds)
            => TryReadPass(offsetSeconds, out double leftover, out double miss) && miss <= MissLimitMeters
                ? leftover : double.NaN;

        /// <summary>The angle (radians, about the planet's axis) a flight launched
        /// <paramref name="offsetSeconds"/> after the recorded one is turned by. Pure.</summary>
        internal double TurnRadians(double offsetSeconds)
            => turnRate * offsetSeconds + (followsMoon ? AheadOfItsMean(offsetSeconds) : 0.0);

        /// <summary>The angle (radians, about the planet's axis) the moon has gone round in
        /// <paramref name="offsetSeconds"/>, whatever the flight turns with. Pure.</summary>
        internal double MoonRadians(double offsetSeconds) => moonRate * offsetSeconds + AheadOfItsMean(offsetSeconds);

        /// <summary>A path that turns at <paramref name="planetName"/>, whose ground turns
        /// <paramref name="planetRate"/> radians a second, as far as the moon goes round. Pure.</summary>
        internal LoopPathTurn PathTurnWithTheMoon(string planetName, double planetRate)
            => new LoopPathTurn(new Dictionary<string, double>(StringComparer.Ordinal) { [planetName] = moonRate / planetRate },
                offsetSeconds => Math.Abs(offsetSeconds) < 1.0 ? 1.0 : MoonRadians(offsetSeconds) / (moonRate * offsetSeconds));

        // Read over one lap of the moon when any time is a launch time, else at the steps ahead. On a step
        // the path has turned by as much as the moon has gone round, so the moon's place on its lap says
        // all: the lap is read once and the steps are looked up in it.
        private double ReadUsableShare()
        {
            if (AnyTime)
            {
                int good = 0;
                for (int i = 0; i < ShareSamples; i++)
                {
                    TryReadPass(i * (moon.Period / ShareSamples), out _, out double miss);
                    FurthestMissMeters = Math.Max(FurthestMissMeters, miss);
                    if (miss <= MissLimitMeters)
                        good++;
                }
                return good / (double)ShareSamples;
            }
            var inPlace = new bool[PhaseCells];
            for (int i = 0; i < PhaseCells; i++)
                inPlace[i] = IsInPlaceAfter((i + 0.5) / PhaseCells);
            return ReadStepsAhead((steps, laps) => inPlace[(int)((laps - Math.Floor(laps)) * PhaseCells) % PhaseCells]);
        }

        // The share of the steps ahead the moon is in place on, and the longest run it is not.
        private double ReadStepsAhead(Func<int, double, bool> inPlace)
        {
            int good = 0;
            int steps = (int)Math.Min(MaxStepsAhead, Math.Max(ShareSamples, HoldsForSeconds / PeriodSeconds));
            double lapsPerStep = PeriodSeconds / moon.Period;
            int silent = 0;
            for (int i = 0; i < steps; i++)
            {
                double laps = i * lapsPerStep;
                if (i == 0 || inPlace(i, laps))
                {
                    good++;
                    silent = 0;
                }
                else if (++silent > SilentSteps)
                    SilentSteps = silent;
            }
            return good / (double)steps;
        }

        // The moon that share of a lap on from the recorded flight, against the path turned as far.
        private bool IsInPlaceAfter(double shareOfLap)
        {
            double angle = TwoPi * shareOfLap * Math.Sign(moonRate), c = Math.Cos(angle), s = Math.Sin(angle);
            double worst = 0.0;
            for (int i = 0; i < crossingUTs.Length; i++)
            {
                Vector3d r = recorded[i];
                moon.GetStateAtUT(crossingUTs[i] + shareOfLap * moon.Period, out Vector3d now, out _);
                double dx = c * r.x - s * r.y - now.x, dy = s * r.x + c * r.y - now.y, dz = r.z - now.z;
                worst = Math.Max(worst, Math.Sqrt(dx * dx + dy * dy + dz * dz));
            }
            FurthestMissMeters = Math.Max(FurthestMissMeters, worst);
            return worst <= MissLimitMeters;
        }

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "every=" + PeriodSeconds.ToString("F2", ic) + "s turn="
                + (TurnRadians(PeriodSeconds) * 180.0 / Math.PI % 360.0).ToString("F2", ic) + "deg missLimit="
                + MissLimitMeters.ToString("F0", ic) + "m usable=" + UsableShare.ToString("F3", ic)
                + (AnyTime ? " anyTime" : (smallSteps ? " smallSteps" : "") + " silent=" + SilentSteps.ToString(ic))
                + " drawn=" + PathTurn + (tour != null ? " tour=" + tour : "") + (bends != null ? " aimed=[" + bends + "]" : "");
        }
    }
}
