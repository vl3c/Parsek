using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    // The live half of a moon launch's turned windows (MoonLaunchTurns): which departure turn a window
    // asks for when its ship leaves the planet at a given instant, from the same window build that later
    // draws it, and what the moon itself goes round: the planet's pole, or a tilted orbit's own normal.
    internal sealed partial class ReaimPlaybackResolver
    {
        internal const string MoonTurnNoBodies = "bodies-not-loaded";
        /// <summary>The moon's orbit is not round: no turn carries it along, so the recorded climb would
        /// stand beside the moon.</summary>
        internal const string MoonTurnOrbitNotRound = "moon-orbit-not-round";
        internal const string MoonTurnNoWindow = "window-not-re-aimed";

        // Answers by (member, digest of the unturned unit, departure UT): the flight, the map and the
        // Missions window each build their own unit of one mission and ask the same instants.
        private readonly Dictionary<(string memberId, ulong digest, double departureUT, bool exitFixed, bool quickly), MoonTurnAnswer> moonTurnAnswers
            = new Dictionary<(string memberId, ulong digest, double departureUT, bool exitFixed, bool quickly), MoonTurnAnswer>();
        // A launch from the ground of a slow planet asks for 31 hours, a flight may have 20 ships, and each is asked
        // for the launch under way and the next: with less room every rebuild of the units solves them all again.
        private const int MaxMoonTurnAnswers = 8192;

        /// <summary>Whole windows worked out for <see cref="SolveMoonTurnAt"/> since the start, the kept answers not counted.</summary>
        internal int MoonTurnSolves { get; private set; }
        /// <summary>How many of them left out the way in to the target's moon.</summary>
        internal int QuickMoonTurnSolves { get; private set; }

        /// <summary>
        /// The departure turn window geometry asks for when the ship leaves the planet at
        /// <paramref name="departureUT"/>: the whole window build at that instant, so the angle is the one
        /// the window built for that launch time turns by. With <paramref name="exitFixed"/> the turn is where
        /// the moon stands then, and the question is only whether the window solves from there. <paramref name="window"/> says how
        /// long the ship flies (<see cref="WindowPaths"/>). Asked <paramref name="quickly"/> no other way in to the target's
        /// moon is looked for (<see cref="MoonTurnAnswer.MoonWayLeftOut"/>). Never throws. Logs nothing: the window that is
        /// flown logs its own build.
        /// </summary>
        internal MoonTurnAnswer SolveMoonTurnAt(
            in ReaimMemberKey member, IReadOnlyList<OrbitSegment> segments,
            ReaimMissionPlan plan, ReaimWindowPlanner.ReaimWindowSchedule schedule, double departureUT,
            bool exitFixed = false, long window = 0, bool quickly = false)
        {
            var key = (member.MemberId, member.Digest, departureUT, exitFixed, quickly);
            if (moonTurnAnswers.TryGetValue(key, out MoonTurnAnswer known)
                || (under != null && under.moonTurnAnswers.TryGetValue(key, out known)))
                return known;
            MoonTurnSolves++;
            if (quickly)
                QuickMoonTurnSolves++;
            ReaimWindowPlanner.ReaimWindowSchedule trial = schedule;
            trial.MoonLaunch = null;
            trial.FirstDepartureUT = departureUT;
            trial.Paths = null;
            trial.TrialFlightTimeChangeSeconds = schedule.Paths?.FlightTimeChangeSeconds(window) ?? 0.0;
            // The unturned launches are whole moon orbits from the recorded one, so this is where the moon
            // stands past its recorded place.
            plan.MoonTurnFixed = exitFixed;
            plan.LeavesOutTheMoonWay = quickly ? new MoonWayLeftOut() : null;
            if ((plan.MoonTurnAxis != null || exitFixed) && schedule.MoonLaunch != null)
                plan.MoonStandsDegrees = 360.0
                    * ((departureUT - schedule.FirstDepartureUT) / schedule.MoonLaunch.TurnPeriodSeconds % 1.0);
            if (schedule.MoonLaunch?.LeavesAStationAtThePlanet == true)
                plan.MoonStandsDegrees = schedule.MoonLaunch.Station.Lap.PathDegrees(plan.MoonStandsDegrees);
            // The wait at the target that goes with this departure, as window 0 of the trial reads it.
            plan.LandingHold = plan.LandingHold.ArrivingLater(
                departureUT - schedule.FirstDepartureUT + trial.TrialFlightTimeChangeSeconds);
            plan.LandingHold.WindowOffsetSeconds = null;
            var answer = new MoonTurnAnswer();
            try
            {
                using (ParsekLog.SuppressScope())
                {
                    List<OrbitSegment> built = BuildWindowSegments(
                        member.MemberId, ReaimFlightRows.BuiltFrom(plan.FlightRows, member.MemberId, segments), plan, trial, 0,
                        out _, out _, out double arrivalTurnDeg, out double psiDeg, out string decline, out _, out _,
                        out double bend);
                    answer.PsiDeg = psiDeg;
                    answer.Decline = decline ?? (built == null ? MoonTurnNoWindow : null);
                    // A declined arrival turn is exactly 0.
                    answer.BendMetersPerSecond = bend;
                    answer.ArrivalJumps = plan.OrbitArrivalTurnEligible && arrivalTurnDeg == 0.0;
                }
            }
            catch (Exception ex)
            {
                answer.Decline = MoonTurnNoWindow;
                answer.Detail = ex.GetType().Name;
            }
            answer.MoonWayLeftOut = plan.LeavesOutTheMoonWay?.Asked == true;
            answer.Detail = answer.Detail
                ?? "departure=" + departureUT.ToString("R", CultureInfo.InvariantCulture);
            if (moonTurnAnswers.Count >= MaxMoonTurnAnswers)
                moonTurnAnswers.Clear();
            moonTurnAnswers[key] = answer;
            return answer;
        }

        /// <summary>
        /// Null when a turn carries the moon <paramref name="moonName"/> along its own orbit: from where it is
        /// at <paramref name="exitUT"/>, twelve steps of its orbit <paramref name="periodSeconds"/> all land
        /// within a thousandth of its SOI. The planet's pole is asked first and leaves <paramref name="axis"/>
        /// null; a moon it misses is asked for its orbit's own normal, handed back in
        /// <paramref name="axis"/>. Else the reason, with the worst miss. Never throws.
        /// </summary>
        internal static string MoonTurnMissesTheMoon(
            string moonName, string planetName, double exitUT, double periodSeconds,
            out LaunchTurnAxis axis, out string detail)
        {
            axis = null;
            detail = null;
            try
            {
                CelestialBody moon = FindBody(moonName), planet = FindBody(planetName);
                if (moon == null || moon.orbit == null || planet == null)
                {
                    detail = moonName;
                    return MoonTurnNoBodies;
                }
                Vector3d at = moon.orbit.getRelativePositionAtUT(exitUT);
                if (OrbitArrivalTurn.EndpointWithinTolerance(
                        WorstMiss(moon, exitUT, periodSeconds, Pole), moon.sphereOfInfluence))
                    return null;
                // In the frame the positions are read in, which only this check uses.
                double miss = WorstMiss(moon, exitUT, periodSeconds,
                    Vector3d.Cross(at, moon.orbit.getRelativePositionAtUT(exitUT + 0.25 * periodSeconds)).normalized);
                if (OrbitArrivalTurn.EndpointWithinTolerance(miss, moon.sphereOfInfluence))
                {
                    axis = new LaunchTurnAxis(
                        TrajectoryMath.AxisTurn.OrbitNormal(moon.orbit.inclination, moon.orbit.LAN),
                        planet.initialRotation, moon.initialRotation);
                    return null;
                }
                detail = "miss=" + (miss / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + "km";
                return MoonTurnOrbitNotRound;
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name;
                return MoonTurnNoBodies;
            }
        }

        private static readonly Vector3d Pole = new Vector3d(0.0, 0.0, 1.0);

        // How far a body strays from where turning its place at fromUT about an axis puts it, at worst over
        // twelve steps of its orbit.
        private static double WorstMiss(CelestialBody moon, double fromUT, double periodSeconds, Vector3d about)
        {
            Vector3d at = moon.orbit.getRelativePositionAtUT(fromUT);
            double worst = 0.0;
            for (int step = 1; step <= 12; step++)
            {
                Vector3d there = moon.orbit.getRelativePositionAtUT(fromUT + step / 12.0 * periodSeconds);
                worst = Math.Max(worst,
                    (TrajectoryMath.AxisTurn.About(about, step * 30.0).Rotate(at) - there).magnitude);
            }
            return worst;
        }

        /// <summary>
        /// How far, as a share of its sphere of influence, <paramref name="moonName"/> strays from where a turn
        /// about its planet's pole puts it, from its place at <paramref name="fromUT"/> on; NaN when its orbit
        /// cannot be read. Never throws.
        /// </summary>
        internal static double MoonOffPoleTurn(string moonName, double fromUT, double periodSeconds)
        {
            try
            {
                CelestialBody moon = FindBody(moonName);
                return moon == null || moon.orbit == null
                    ? double.NaN : WorstMiss(moon, fromUT, periodSeconds, Pole) / moon.sphereOfInfluence;
            }
            catch (Exception)
            {
                return double.NaN;
            }
        }

        /// <summary>
        /// <paramref name="axis"/> for a flight that starts on the ground of <paramref name="moonName"/>, from
        /// where the ship was recorded round the planet (<paramref name="atPlanet"/>) when it left the moon at
        /// <paramref name="exitUT"/>; null when either orbit cannot be read there. The stored element frame
        /// throughout: its answer turns stored elements and depends on no live angle. Never throws.
        /// </summary>
        internal static LaunchTurnAxis MoonTurnAxisFromGround(
            LaunchTurnAxis axis, string moonName, string planetName, double exitUT, OrbitSegment atPlanet)
        {
            CelestialBody moon = FindBody(moonName), planet = FindBody(planetName);
            if (axis == null || moon == null || moon.orbit == null || planet == null)
                return null;
            Orbit o = moon.orbit;
            var moonOrbit = new OrbitSegment
            {
                bodyName = planetName, inclination = o.inclination, eccentricity = o.eccentricity,
                semiMajorAxis = o.semiMajorAxis, longitudeOfAscendingNode = o.LAN,
                argumentOfPeriapsis = o.argumentOfPeriapsis, meanAnomalyAtEpoch = o.meanAnomalyAtEpoch, epoch = o.epoch,
            };
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    moonOrbit, planet.gravParameter, out BallisticExtrapolator.TwoBodyOrbit moonPath)
                || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    atPlanet, planet.gravParameter, out BallisticExtrapolator.TwoBodyOrbit shipPath))
                return null;
            Vector3d moonAt = moonPath.GetPositionAtUT(exitUT);
            return axis.FromGround(moonName, moonAt, shipPath.GetPositionAtUT(exitUT) - moonAt);
        }

        /// <summary>What a turned window's ships fly between their moon and the planet's edge when they are aimed
        /// there (<see cref="MoonLaunchAim"/>); null on every other window.</summary>
        private static AimedMoonExit AimedExitOf(
            in ReaimMissionPlan plan, in ReaimWindowPlanner.ReaimWindowSchedule schedule, long window)
            => plan.MoonTurnEligible && plan.MoonExitAim != null && schedule.MoonLaunch?.Turns != null
                ? schedule.MoonLaunch.Turns.For(window).Exit : null;

        /// <summary>The line of a window whose ships are aimed on the way from their moon. Harness lanes match
        /// it. Pure.</summary>
        internal static string FormatMoonExitAimed(string memberId, long window, string moon, AimedMoonExit exit)
            => $"moon exit aimed member={memberId} window={window.ToString(CultureInfo.InvariantCulture)} " +
                $"moon={moon ?? "?"} {exit.Describe()}";

        /// <summary>The line a turned window of a moon launch prints once, at its build: the departure
        /// turn's own head (<see cref="FormatDepartureTurnEngaged"/>), then the moon it leaves and how far
        /// from the window's best day. Lane V50M matches it. Pure.</summary>
        internal static string FormatMoonTurnEngaged(
            string memberId, long window, double departPsiDeg, double residualDeg, string moon, double offBestSeconds,
            string ground = null, bool isStation = false)
        {
            var ic = CultureInfo.InvariantCulture;
            return $"departure turn engaged member={memberId} window={window.ToString(ic)} " +
                $"psiD={departPsiDeg.ToString("F3", ic)} left={residualDeg.ToString("F2", ic)} " +
                (ground != null ? $"ground={ground} " : $"{(isStation ? "station" : "moon")}={moon ?? "?"} ") + $"offBest={offBestSeconds.ToString("F1", ic)}";
        }
    }
}
