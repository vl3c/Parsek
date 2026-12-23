using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    // The live half of a moon launch's turned windows (MoonLaunchTurns): which departure turn a window
    // asks for when its ship leaves the planet at a given instant, from the same window build that later
    // draws it, and whether the moon itself goes round the way a turn about the planet's pole moves it.
    internal sealed partial class ReaimPlaybackResolver
    {
        internal const string MoonTurnNoBodies = "bodies-not-loaded";
        /// <summary>The moon's orbit is tilted or not round: a turn about the planet's pole leaves the
        /// recorded climb beside the moon.</summary>
        internal const string MoonTurnTiltedOrbit = "moon-orbit-tilted";
        internal const string MoonTurnNoWindow = "window-not-re-aimed";

        // Answers by (member, digest of the unturned unit, departure UT): the flight, the map and the
        // Missions window each build their own unit of one mission and ask the same instants.
        private readonly Dictionary<(string memberId, ulong digest, double departureUT), MoonTurnAnswer> moonTurnAnswers
            = new Dictionary<(string memberId, ulong digest, double departureUT), MoonTurnAnswer>();
        private const int MaxMoonTurnAnswers = 512;

        /// <summary>
        /// The departure turn window geometry asks for when the ship leaves the planet at
        /// <paramref name="departureUT"/>: the whole window build at that instant, so the angle is the one
        /// the window built for that launch time turns by. Never throws. Logs nothing: the window that is
        /// flown logs its own build.
        /// </summary>
        internal MoonTurnAnswer SolveMoonTurnAt(
            in ReaimMemberKey member, IReadOnlyList<OrbitSegment> segments,
            ReaimMissionPlan plan, ReaimWindowPlanner.ReaimWindowSchedule schedule, double departureUT)
        {
            var key = (member.MemberId, member.Digest, departureUT);
            if (moonTurnAnswers.TryGetValue(key, out MoonTurnAnswer known))
                return known;
            ReaimWindowPlanner.ReaimWindowSchedule trial = schedule;
            trial.MoonLaunch = null;
            trial.FirstDepartureUT = departureUT;
            var answer = new MoonTurnAnswer();
            try
            {
                using (ParsekLog.SuppressScope())
                {
                    List<OrbitSegment> built = BuildWindowSegments(member.MemberId, segments, plan, trial, 0,
                        out _, out _, out _, out double psiDeg, out string decline);
                    answer.PsiDeg = psiDeg;
                    answer.Decline = decline ?? (built == null ? MoonTurnNoWindow : null);
                }
            }
            catch (Exception ex)
            {
                answer.Decline = MoonTurnNoWindow;
                answer.Detail = ex.GetType().Name;
            }
            answer.Detail = answer.Detail
                ?? "departure=" + departureUT.ToString("R", CultureInfo.InvariantCulture);
            if (moonTurnAnswers.Count >= MaxMoonTurnAnswers)
                moonTurnAnswers.Clear();
            moonTurnAnswers[key] = answer;
            return answer;
        }

        /// <summary>
        /// Null when a turn about the planet's pole carries the moon <paramref name="moonName"/> along its
        /// own orbit: from where it is at <paramref name="exitUT"/>, twelve steps of its orbit
        /// <paramref name="periodSeconds"/> all land within a thousandth of its SOI. Else the reason, with
        /// the worst miss. Never throws.
        /// </summary>
        internal static string MoonTurnMissesTheMoon(
            string moonName, double exitUT, double periodSeconds, out string detail)
        {
            detail = null;
            try
            {
                CelestialBody moon = FindBody(moonName);
                if (moon == null || moon.orbit == null)
                {
                    detail = moonName;
                    return MoonTurnNoBodies;
                }
                Vector3d at = moon.orbit.getRelativePositionAtUT(exitUT);
                double worst = 0.0;
                for (int step = 1; step <= 12; step++)
                {
                    double turn = step * Math.PI / 6.0, c = Math.Cos(turn), s = Math.Sin(turn);
                    var turned = new Vector3d(at.x * c - at.y * s, at.x * s + at.y * c, at.z);
                    Vector3d there = moon.orbit.getRelativePositionAtUT(exitUT + step / 12.0 * periodSeconds);
                    worst = Math.Max(worst, (turned - there).magnitude);
                }
                if (OrbitArrivalTurn.EndpointWithinTolerance(worst, moon.sphereOfInfluence))
                    return null;
                detail = "miss=" + (worst / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + "km";
                return MoonTurnTiltedOrbit;
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name;
                return MoonTurnNoBodies;
            }
        }

        /// <summary>The line a turned window of a moon launch prints once, at its build: the departure
        /// turn's own head (<see cref="FormatDepartureTurnEngaged"/>), then the moon it leaves and how far
        /// from the window's best day. Lane V50M matches it. Pure.</summary>
        internal static string FormatMoonTurnEngaged(
            string memberId, long window, double departPsiDeg, double residualDeg, string moon, double offBestSeconds)
        {
            var ic = CultureInfo.InvariantCulture;
            return $"departure turn engaged member={memberId} window={window.ToString(ic)} " +
                $"psiD={departPsiDeg.ToString("F3", ic)} left={residualDeg.ToString("F2", ic)} " +
                $"moon={moon ?? "?"} offBest={offBestSeconds.ToString("F1", ic)}";
        }
    }
}
