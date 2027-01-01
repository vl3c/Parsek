using System;
using System.Collections.Generic;
using Parsek.Reaim;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // A moon on a tilted or stretched orbit is not on the turned path when the ship gets there, and one
    // that turns by itself does not stand under it as recorded. The ship then changes its course once on
    // the way (owner ruling 2026-12-23, rules file section 16): the coast to the moon, and the one back, is
    // aimed again for every launch (MoonBends), and all the rest is flown turned as before.
    //
    // The path at the planet turns with the planet's ground when the flight touches it, else it follows the
    // moon. The part at the moon turns with the moon's ground when the flight touches it, else with the rest:
    // where the two differ the ship passes the moon's edge at an angle, and a launch where that angle is
    // too wide is left out.
    internal sealed partial class MoonTurn
    {
        // One lap of the moon in degrees: where in it the ships can be aimed.
        private const int AimCells = 360;
        // A flight that leaves less often than once in three of Kerbin's years has no launches worth a clock.
        private const double MaxSilentSeconds = 2.8e7;

        private MoonBends bends;
        private double moonSideRate;
        private bool touchesMoon;
        // The path follows the moon itself, which runs ahead of its mean and behind it.
        private bool followsMoon;
        private double recordedAzimuth;
        // The answers of the launches asked about last: the schedule asks, then every scene that draws them.
        private readonly Dictionary<MoonLaunch, MoonBend.Aim[]> aims = new Dictionary<MoonLaunch, MoonBend.Aim[]>();
        private const int AimsKept = 256;

        /// <summary><see cref="PathTurn"/> with the part at the moon turned with the moon's ground. Of an aimed flight
        /// alone.</summary>
        internal LoopPathTurn PathTurnOverTheGround { get; private set; }

        /// <summary>The coasts that are aimed for each launch; null when the whole flight is only turned.</summary>
        internal MoonBends Bends => bends;

        /// <summary>
        /// The launches of <paramref name="trip"/> with its ships aimed at the moon on the way, for a moon that
        /// <see cref="TryBuild"/> refused; or null with <paramref name="reason"/>.
        /// <paramref name="pieces"/> is every recording the flight draws, <paramref name="ways"/> what its two
        /// ways may do besides. <paramref name="moonBody"/> and <paramref name="tilt"/>: how the part at the moon is turned
        /// into the orbit of a station there (<see cref="StationOverhead.TiltAt"/>). Pure.
        /// </summary>
        internal static MoonTurn TryBuildAimed(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, in StationLiveOrbit moonOrbit,
            in TrajectoryMath.BoundaryFrame.BodyRotation planet, double moonGravParameter,
            double moonSpinSeconds, double moonReachMeters, out string reason, MoonBends.Ways ways = default,
            in TrajectoryMath.BoundaryFrame.BodyRotation moonBody = default, Func<double, double, TrajectoryMath.AxisTurn?> tilt = null,
            Func<MoonTurn, StationOverhead> homeStation = null, SpeedLimits limits = default)
        {
            if (!moonOrbit.Found || !(moonOrbit.Elements.eccentricity < 1.0)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(moonOrbit.Elements, moonOrbit.BodyGravParameter, out TwoBodyOrbit moon)
                || !(moon.Period > 0.0) || trip.CrossingUTs == null || trip.CrossingUTs.Length == 0)
                return Refuse("the moon's orbit does not propagate", out reason);
            if (!planet.Rotates || !Finite(planet.RotationPeriod) || planet.RotationPeriod == 0.0
                || !Finite(moonSpinSeconds) || moonSpinSeconds == 0.0)
                return Refuse("the planet or the moon does not turn", out reason);

            moon.GetStateAtUT(trip.CrossingUTs[0], out Vector3d position, out Vector3d velocity);
            double moonRate = TwoPi / moon.Period * Math.Sign(position.x * velocity.y - position.y * velocity.x);
            double planetRate = TwoPi / planet.RotationPeriod, moonSpinRate = TwoPi / moonSpinSeconds;
            double moonSpeed = TwoPi * moonOrbit.Elements.semiMajorAxis / moon.Period;
            double turnRate = trip.TouchesPlanet ? planetRate : trip.TouchesMoon ? moonSpinRate : moonRate;
            double rate = moonRate - turnRate;
            bool anyTime = Math.Abs(rate) <= SamePeriod * Math.Abs(turnRate);
            // The bends make up for a moon that has wandered off, so only the years count here.
            if (!anyTime && TwoPi / Math.Abs(rate) > HoldsForSeconds / ShareSamples)
                return Refuse("the moon hangs almost still over the ground", out reason);

            var shares = new Dictionary<string, double>(StringComparer.Ordinal);
            if (!trip.TouchesPlanet)
                shares[trip.PlanetName] = turnRate / planetRate;
            if (!trip.TouchesMoon)
                shares[trip.MoonName] = turnRate / moonSpinRate;
            var turn = new MoonTurn(moon, turnRate, moonRate, moonSpeed, trip.CrossingUTs)
            {
                AnyTime = anyTime,
                planetBody = planet,
                MoonDaySeconds = moonSpinSeconds,
                followsMoon = !trip.TouchesPlanet,
                touchesMoon = trip.TouchesMoon,
                moonSideRate = trip.TouchesMoon ? moonSpinRate : turnRate,
                recordedAzimuth = Math.Atan2(position.y, position.x),
                PeriodSeconds = anyTime ? moon.Period / AnyTimeSteps : TwoPi / Math.Abs(rate),
                MissLimitMeters = MissShareOfReach * moonReachMeters,
            };
            ways.Planet = planet;
            string moonName = trip.MoonName;
            if (homeStation != null)
            {
                turn.HomeStation = homeStation(turn);
                if (turn.HomeStation == null)
                    return Refuse("the station it comes home to cannot be met on the turned path", out reason);
                ways.HomeTilt = turn.HomeTiltNear;
            }
            turn.PathTurn = shares.Count == 0 ? LoopPathTurn.WithGround
                : new LoopPathTurn(shares, turn.followsMoon ? turn.OverMeanTurn : (Func<double, double>)null);
            var overTheGround = new Dictionary<string, double>(shares, StringComparer.Ordinal);
            overTheGround.Remove(moonName);
            turn.PathTurnOverTheGround = new LoopPathTurn(overTheGround, turn.followsMoon ? turn.OverMeanTurn : (Func<double, double>)null);
            turn.bends = MoonBends.TryRead(trip, pieces, moonOrbit.BodyGravParameter,
                name => string.Equals(name, moonName, StringComparison.Ordinal) ? moonGravParameter : double.NaN,
                moonReachMeters, new MoonBend.Limits(MoonBends.BurnLimitFor(moonOrbit.Elements.inclination, moonSpeed, limits)),
                turn.PlaceOnLap, out reason, ways: ways, tilt: tilt, lapSeconds: moon.Period);
            if (turn.bends == null)
                return null;
            turn.Tilts(moonBody, tilt);
            turn.UsableShare = turn.ReadAimedShare();
            // The windows it would wait for instead need the moon, and its ground, back in their very places:
            // these come more often. Where any time is a launch time a whole lap of the moon always fits.
            if (!anyTime && (turn.UsableShare <= 0.0 || turn.SilentSteps * turn.PeriodSeconds > MaxSilentSeconds))
                return Refuse($"the ships can be aimed at the moon too seldom [{turn}]", out reason);
            return turn;
        }

        /// <summary>Whether a ship of <paramref name="trip"/> makes a burn soon after the moon that is dearer than any on the way may
        /// be (<see cref="MoonBend.Burn"/>). Pure.</summary>
        internal static bool MakesAnEarlyBurn(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, in StationLiveOrbit moonOrbit, double moonGravParameter, SpeedLimits limits)
        {
            if (!moonOrbit.Found || !(moonOrbit.Elements.eccentricity < 1.0)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(moonOrbit.Elements, moonOrbit.BodyGravParameter, out TwoBodyOrbit moon)
                || !(moon.Period > 0.0))
                return false;
            return MoonBends.MakesAnEarlyBurn(trip, pieces, moonOrbit.BodyGravParameter, new MoonBends.Target
            {
                Name = trip.MoonName, GravParameter = moonGravParameter,
                Limit = new MoonBend.Limits(MoonBends.BurnLimitFor(
                    moonOrbit.Elements.inclination, TwoPi * moonOrbit.Elements.semiMajorAxis / moon.Period, limits)),
            });
        }

        // The moon a share of its lap after a recorded instant, and the turn of the path of a launch that
        // finds it there: on a step the path has turned as far as the moon has gone round.
        private void PlaceOnLap(
            double crossingUT, double shareOfLap, out Vector3d position, out Vector3d velocity, out double turnRadians)
        {
            double later = shareOfLap * moon.Period;
            moon.GetStateAtUT(crossingUT + later, out position, out velocity);
            turnRadians = moonRate * later + (followsMoon ? AheadOfItsMean(later) : 0.0);
        }

        // How far the moon has come round further than its mean rate gives, at the first crossing (radians).
        private double AheadOfItsMean(double offsetSeconds)
        {
            moon.GetStateAtUT(crossingUTs[0] + offsetSeconds, out Vector3d now, out _);
            double ahead = (Math.Atan2(now.y, now.x) - recordedAzimuth - moonRate * offsetSeconds) % TwoPi;
            return ahead > Math.PI ? ahead - TwoPi : ahead < -Math.PI ? ahead + TwoPi : ahead;
        }

        private double OverMeanTurn(double offsetSeconds)
            => Math.Abs(offsetSeconds) < 1.0 ? 1.0 : TurnRadians(offsetSeconds) / (turnRate * offsetSeconds);

        /// <summary>
        /// The coasts of <paramref name="launch"/>, in the order of <see cref="MoonBends.All"/>. False when one of
        /// them asks too much of its ship.
        /// </summary>
        internal bool TryAim(in MoonLaunch launch, out MoonBend.Aim[] aimed)
        {
            aimed = null;
            if (bends == null || !Finite(launch.OffsetSeconds))
                return false;
            if (!aims.TryGetValue(launch, out aimed))
            {
                if (aims.Count >= AimsKept)
                    aims.Clear();
                aims[launch] = aimed = AimAll(launch);
            }
            return aimed != null;
        }

        private MoonBend.Aim[] AimAll(in MoonLaunch launch)
        {
            if (tour != null)
            {
                double pathTurn = TurnRadians(launch.OffsetSeconds) % TwoPi;
                return tour.MeetsStations && !MayMeet(launch.OffsetSeconds, pathTurn, tour.PriceAt(launch.OffsetSeconds)) ? null
                    : tour.AimAll(bends, launch.OffsetSeconds, pathTurn, launch.Home);
            }
            var result = new MoonBend.Aim[bends.All.Count];
            for (int i = 0; i < result.Length; i++)
                if (!TryAimOne(bends.All[i], launch.OffsetOf(bends.All[i].Leg), launch.Of(bends.All[i].Leg), out result[i]))
                    return null;
            return result;
        }

        /// <summary>One coast of a flight that is at the moon <paramref name="offsetSeconds"/> later than recorded.
        /// False when it asks too much of its ship. Pure.</summary>
        internal bool TryAimOne(MoonBend bend, double offsetSeconds, MoonLaunch.Way way, out MoonBend.Aim aim)
        {
            aim = default;
            MoonBend.Aim? carrier = null;
            if (bend.Carrier != null)
            {
                if (!TryAimOne(bend.Carrier, offsetSeconds, way, out MoonBend.Aim with))
                    return false;
                carrier = with;
            }
            double pathTurn = TurnRadians(offsetSeconds) % TwoPi;
            double moonSideTurn = touchesMoon || bend.EndsWithGround ? TwoPi / MoonDaySeconds * offsetSeconds % TwoPi : pathTurn;
            moon.GetStateAtUT(bend.CrossingUT + offsetSeconds, out Vector3d position, out Vector3d velocity);
            return bend.TryAim(pathTurn, moonSideTurn, position, velocity, out aim, way, TiltAt(bend.Moon, offsetSeconds, moonSideTurn),
                    bend.Leg == MoonLeg.Home ? HomeTiltAt(offsetSeconds + way.ExtraSeconds) : null, carrier)
                && bends.Limit.Allow(aim);
        }

        // The lap is read once with the part at the moon turned like the rest. A launch where the two differ
        // by an angle bends the path at the moon's edge by up to its chord more.
        private double ReadAimedShare()
        {
            var edgeSteps = new double[AimCells];
            var carriers = new Dictionary<MoonBend, MoonBend.Aim>();
            var ahead = new double[AimCells];
            for (int i = 0; i < AimCells; i++)
            {
                double share = (i + 0.5) / AimCells;
                ahead[i] = followsMoon ? AheadOfItsMean(share * moon.Period) : 0.0;
                for (int b = 0; b < bends.All.Count && !double.IsInfinity(edgeSteps[i]); b++)
                {
                    MoonBend.Aim? carrier = null;
                    // A ship that is let go comes after the one it begins on.
                    if (bends.All[b].Carrier != null)
                        carrier = carriers[bends.All[b].Carrier];
                    PlaceOnLap(bends.All[b].CrossingUT, share, out Vector3d position, out Vector3d velocity, out double turn);
                    edgeSteps[i] = bends.All[b].TryAim(turn, turn, position, velocity, out MoonBend.Aim aim,
                            planetTilt: bends.All[b].Leg == MoonLeg.Home ? HomeTiltNear(share * moon.Period) : null, carrier: carrier)
                        && bends.Limit.Allow(aim) ? Math.Max(edgeSteps[i], aim.EdgeStep) : double.PositiveInfinity;
                    carriers[bends.All[b]] = aim;
                }
            }
            bool Allowed(int cell, double apart) => edgeSteps[cell]
                + (touchesMoon ? 2.0 * Math.Abs(Math.Sin((apart - ahead[cell]) / 2.0)) : 0.0) <= bends.Limit.EdgeStep;
            if (AnyTime)
            {
                int good = 0;
                for (int i = 0; i < AimCells; i++)
                    if (Allowed(i, 0.0))
                        good++;
                return good / (double)AimCells;
            }
            double perStep = (moonSideRate - turnRate) * PeriodSeconds;
            return ReadStepsAhead((step, laps) =>
                Allowed((int)((laps - Math.Floor(laps)) * AimCells) % AimCells, step * perStep));
        }
    }
}
