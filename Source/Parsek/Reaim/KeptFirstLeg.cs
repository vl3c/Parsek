using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.Reaim
{
    /// <summary>
    /// The part of a flight's Sun coast that is flown as recorded before its transfer burn (plan
    /// docs/dev/plans/plan-reaim-two-arc-trips.md): the Sun orbits from the launch planet's edge to the
    /// burn. Every launch turns them about the pole with the launch planet's direction of travel
    /// (<c>ReaimPlaybackResolver.TryKeptLegTurn</c>) and solves only the arc after the burn. The plan's
    /// <c>RecordedDepartureUT</c> is then the burn, not the edge. Whole turns round the Sun are left out, one
    /// <see cref="Cuts"/> entry an orbit, so only the last part of a turn is waited (rules file section 15
    /// <c>long-wait</c>). Immutable. Null on every other plan.
    /// </summary>
    internal sealed partial class KeptFirstLeg
    {
        /// <summary>Whole turns of one orbit that a loop does not fly, in recorded time.</summary>
        internal struct LeftOutTurns
        {
            internal double StartUT, LengthSeconds;
            internal double EndUT => StartUT + LengthSeconds;
        }

        /// <summary>Test-only: every loop is built as if no first leg were ever kept.</summary>
        internal static bool OffForTesting;

        /// <summary>Test-only: no turn of a stay is left out.</summary>
        internal static bool FlyWholeStayForTesting;

        /// <summary>A burn later than this share of the trip (whole turns of the stay left out) refuses the
        /// loop: the short last arc cannot make up for where the target is.</summary>
        internal const double MaxBurnTripFraction = 0.8;

        /// <summary>A launch whose burn turns the path this much more than the recorded burn did is
        /// refused, degrees.</summary>
        internal const double MaxExtraBurnTurnDeg = 30.0;

        /// <summary>How many launches a loop's build line answers for.</summary>
        internal const int LaunchesAskedAtBuild = 11;

        // Whole loop, known when it is built.
        internal const string ReasonBurnLate = "burn-late";
        internal const string ReasonLaunchMoon = "launch-moon";
        internal const string ReasonOtherAtSun = "other-recording-round-the-sun";
        internal const string ReasonCutInStay = "cut-in-the-stay";
        // One launch.
        internal const string ReasonBurnTurn = "burn-turn";
        internal const string ReasonKeptState = "kept-leg-state";
        internal const string ReasonAssemble = "assemble";

        /// <summary>The recorded Sun orbits, one per orbit flown, in order. Each is flown from its own start
        /// to the next one's (the last one to <see cref="BurnUT"/>), so the leg has no holes.</summary>
        internal IReadOnlyList<OrbitSegment> Orbits { get; }

        /// <summary>The recorded launch sphere exit.</summary>
        internal double ExitUT { get; }

        /// <summary>The recorded instant the solved arc starts: the end of the transfer burn, or two hours past the whole
        /// turns of a slow trip (<see cref="EndsWithoutABurn"/>).</summary>
        internal double BurnUT { get; }

        /// <summary>The recorded target sphere entry.</summary>
        internal double ArrivalUT { get; }

        /// <summary>The longest stay on one of the orbits, in turns of it.</summary>
        internal double StayTurns { get; }

        /// <summary>The whole turns of the orbits, as cuts of the loop clock in recorded time, in order: at most
        /// one an orbit, in the middle of its coast, so the ship is still seen leaving the planet's edge and
        /// drifting up to its burn.</summary>
        internal IReadOnlyList<LeftOutTurns> Cuts { get; }

        /// <summary>The least coast flown on either side of a cut, seconds: one turn more is flown rather than
        /// cut into the wait at the planet's edge or the burn.</summary>
        internal const double LeastCoastBesideCutSeconds = 3600.0;

        /// <summary>True for a slow trip: nothing burned where the solved arc starts, two hours past the end of its whole
        /// turns, so a launch may bend there as at the edge of any aimed trip.</summary>
        internal bool EndsWithoutABurn { get; }

        /// <summary>How long the whole turns of the stay took, seconds.</summary>
        private readonly double wholeTurnSeconds;

        private KeptFirstLeg(IReadOnlyList<OrbitSegment> orbits, IReadOnlyList<LeftOutTurns> cuts,
            double exitUT, double burnUT, double arrivalUT, double stayTurns, double wholeTurnSeconds,
            bool endsWithoutABurn)
        {
            EndsWithoutABurn = endsWithoutABurn;
            Cuts = cuts;
            Orbits = orbits;
            ExitUT = exitUT;
            BurnUT = burnUT;
            ArrivalUT = arrivalUT;
            StayTurns = stayTurns;
            this.wholeTurnSeconds = wholeTurnSeconds;
        }

        /// <summary>Where in the trip the burn was, 0 at the launch planet's edge, 1 at the target's. Whole
        /// turns round the Sun bring the ship back to where it was, so they are no part of the trip.</summary>
        internal double BurnTripFraction
            => (BurnUT - ExitUT - wholeTurnSeconds) / (ArrivalUT - ExitUT - wholeTurnSeconds);

        /// <summary>The time left out from <paramref name="recordedUT"/> on, seconds. A launch is at that instant
        /// of the leg this much nearer to its burn than the recording was. Pure.</summary>
        internal double LeftOutAfter(double recordedUT)
        {
            double left = 0.0;
            for (int i = 0; i < Cuts.Count; i++)
                left += Math.Max(0.0, Cuts[i].EndUT - Math.Max(recordedUT, Cuts[i].StartUT));
            return left;
        }

        /// <summary>The cut in orbit <paramref name="index"/>; default when it has none. Pure.</summary>
        internal LeftOutTurns CutOf(int index)
        {
            for (int i = 0; i < Cuts.Count; i++)
                if (Cuts[i].StartUT >= Orbits[index].startUT && Cuts[i].EndUT <= Orbits[index].endUT)
                    return Cuts[i];
            return default(LeftOutTurns);
        }

        /// <summary>All the time left out, seconds.</summary>
        internal double LeftOutSeconds => LeftOutAfter(double.NegativeInfinity);

        /// <summary>The whole turns of one orbit as a cut in the middle of its coast from
        /// <paramref name="fromUT"/> to <paramref name="toUT"/>; false when there is none to leave out. Pure.</summary>
        internal static bool TryCutWholeTurns(
            double fromUT, double toUT, double period, out LeftOutTurns cut)
        {
            double turns = Math.Floor((toUT - fromUT - 2.0 * LeastCoastBesideCutSeconds) / period);
            cut = default(LeftOutTurns);
            if (!(turns >= 1.0))
                return false;
            cut.LengthSeconds = turns * period;
            cut.StartUT = fromUT + 0.5 * (toUT - fromUT - cut.LengthSeconds);
            return true;
        }

        /// <summary>
        /// The whole turns of the transfer that starts at <paramref name="run"/>, as the time they took: the longest that
        /// leaves room for the cut and for an arc to aim, 0 for a transfer of a turn or less. A correction on the way
        /// changes the period, so each piece counts by its own. The ship is then back where the transfer started, so a
        /// slow trip leaves them out like those of a stay (rules file section 15). Pure.
        /// </summary>
        private static double WholeTurnsOfTransfer(
            IReadOnlyList<OrbitSegment> sorted, int run, double arrivalUT, string sun, double sunMu)
        {
            double turns = 0.0, whole = 0.0, latest = arrivalUT - 2.0 * KeptOfSlowTripSeconds;
            for (int i = run; i < sorted.Count && sorted[i].startUT < arrivalUT; i++)
            {
                double period = PeriodOf(sorted[i], sunMu),
                    until = i + 1 < sorted.Count ? Math.Min(sorted[i + 1].startUT, arrivalUT) : arrivalUT;
                if (!string.Equals(sorted[i].bodyName, sun, StringComparison.Ordinal)
                    || !(period > 0.0) || double.IsInfinity(period))
                    return 0.0;
                double after = turns + (until - sorted[i].startUT) / period;
                for (double n = Math.Floor(turns) + 1.0; n <= after; n += 1.0)
                {
                    double at = sorted[i].startUT + (n - turns) * period;
                    if (at <= latest)
                        whole = at - sorted[run].startUT;
                }
                turns = after;
            }
            return whole;
        }

        // What a slow trip flies as recorded: the cut with its least coast on both sides.
        private const double KeptOfSlowTripSeconds = 2.0 * LeastCoastBesideCutSeconds + 1.0;

        private static double PeriodOf(in OrbitSegment orbit, double mu)
            => 2.0 * Math.PI * Math.Sqrt(orbit.semiMajorAxis * orbit.semiMajorAxis * orbit.semiMajorAxis / mu);

        /// <summary>
        /// The kept leg of <paramref name="sorted"/> between its first Sun segment
        /// (<paramref name="firstSun"/>) and the transfer run (<paramref name="runStart"/>); null when the
        /// ship was not on <paramref name="sun"/> orbits all that time, or no whole orbit is left. A transfer of more
        /// than a turn is kept itself, on the orbit it started on, up to two hours past the end of its whole turns
        /// (<see cref="WholeTurnsOfTransfer"/>). Pieces of one orbit are joined. Pure.
        /// </summary>
        internal static KeptFirstLeg From(
            IReadOnlyList<OrbitSegment> sorted, int firstSun, int runStart, double arrivalUT, string sun, double sunMu)
        {
            double exit = sorted[firstSun].startUT, burn = sorted[runStart].startUT,
                slow = WholeTurnsOfTransfer(sorted, runStart, arrivalUT, sun, sunMu);
            if (slow > 0.0)
                burn += slow + KeptOfSlowTripSeconds;
            if (!(burn > exit) || !(arrivalUT > burn))
                return null;
            var orbits = new List<OrbitSegment>();
            var coastEnds = new List<double>(); // where each orbit's last recorded piece ends: a burn may follow
            for (int i = firstSun; i < runStart || (i == runStart && slow > 0.0); i++)
            {
                OrbitSegment s = sorted[i];
                if (!string.Equals(s.bodyName, sun, StringComparison.Ordinal))
                    return null;
                if (orbits.Count > 0 && i < runStart
                    && TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(orbits[orbits.Count - 1], s))
                {
                    coastEnds[orbits.Count - 1] = Math.Min(burn, s.endUT);
                    continue;
                }
                if (s.startUT < burn)
                {
                    orbits.Add(s);
                    coastEnds.Add(Math.Min(burn, s.endUT));
                }
            }
            if (orbits.Count == 0)
                return null;
            double turns = 0.0, whole = 0.0;
            var cuts = new List<LeftOutTurns>();
            for (int i = 0; i < orbits.Count; i++)
            {
                OrbitSegment o = orbits[i];
                o.endUT = i + 1 < orbits.Count ? orbits[i + 1].startUT : burn;
                orbits[i] = o;
                double period = PeriodOf(o, sunMu);
                if (!(period > 0.0) || double.IsInfinity(period))
                    return null; // an open orbit, or no Sun
                if (slow > 0.0 && i == orbits.Count - 1)
                {
                    turns = Math.Max(turns, slow / period);
                    whole += slow;
                    if (!FlyWholeStayForTesting)
                        cuts.Add(new LeftOutTurns { StartUT = o.startUT + 0.5 * KeptOfSlowTripSeconds, LengthSeconds = slow });
                    continue;
                }
                double flown = (o.endUT - o.startUT) / period;
                turns = Math.Max(turns, flown);
                whole += Math.Floor(flown) * period;
                if (!FlyWholeStayForTesting
                    && TryCutWholeTurns(o.startUT, coastEnds[i], period, out LeftOutTurns cut))
                    cuts.Add(cut);
            }
            return new KeptFirstLeg(orbits, cuts, exit, burn, arrivalUT, turns, whole, slow > 0.0);
        }

        /// <summary>
        /// Why a loop's launches cannot be aimed from the burn, null when they can: a late burn, an arrival
        /// that cannot be flown (<c>arrival-</c> and its reason, <see cref="ArrivalRefusal"/>), a flight
        /// that starts at a moon, a loiter cut inside the stay that is not the leg's own (its end, else NaN), a launch side that
        /// cannot turn (<c>launch-</c> and its reason). The two
        /// declines are null for a side that may turn. Pure.
        /// </summary>
        internal string DecideLoop(
            string arrivalDecline, string launchDecline, bool launchesFromMoon, double firstCutEndInStay)
        {
            if (!(BurnTripFraction <= MaxBurnTripFraction))
                return ReasonBurnLate;
            if (arrivalDecline != null)
                return "arrival-" + arrivalDecline;
            if (launchesFromMoon)
                return ReasonLaunchMoon;
            if (!double.IsNaN(firstCutEndInStay))
                return ReasonCutInStay;
            return launchDecline != null ? "launch-" + launchDecline : null;
        }

        /// <summary>
        /// Why the arrival refuses the whole loop, null when it does not, from the plan's answers: whether it may
        /// turn, and why the orbit turn and the landing turn do not take it. An arrival that may turn does not refuse
        /// the loop. Neither does a landing that may not turn: it is aimed at the target's centre, its arrival stands
        /// as recorded, one sphere radius off at the edge like every aimed landing whose arrival is refused, and
        /// <paramref name="keepsPlace"/> names why it does not turn (null: it turns). A landing the descent
        /// trigger times does refuse it, since the trigger would play it before the ship is there. Pure.
        /// </summary>
        internal static string ArrivalRefusal(
            bool mayTurn, string orbitTurnDecline, string landingTurnDecline, bool descentTrigger, out string keepsPlace)
        {
            keepsPlace = null;
            if (mayTurn)
                return null;
            string orbit = orbitTurnDecline ?? "not-decided";
            if (!string.Equals(orbit, OrbitArrivalTurn.ReasonLanding, StringComparison.Ordinal))
                return orbit;
            if (descentTrigger)
                return OrbitArrivalTurn.ReasonDescentTrigger;
            keepsPlace = landingTurnDecline ?? "not-decided";
            return null;
        }

        /// <summary>The bend of the path at a burn from <paramref name="before"/> to
        /// <paramref name="after"/>, degrees. Pure.</summary>
        internal static double BendDegrees(Vector3d before, Vector3d after)
            => Math.Atan2(Vector3d.Cross(before, after).magnitude, Vector3d.Dot(before, after)) * 180.0 / Math.PI;

        /// <summary>
        /// The rotation, in the ship's orbital frame just before the burn (+z along the path, +y away from the
        /// Sun), that takes the recorded push of the burn to this launch's: the ship drawn through the burn is
        /// turned by it, so its engines push the way the drawn path bends. Identity for a burn of no strength.
        /// Pure.
        /// </summary>
        internal static Quaternion ThrustTurn(Vector3d recordedPos, Vector3d recordedBefore, Vector3d recordedAfter,
            Vector3d pos, Vector3d before, Vector3d after)
        {
            Vector3 from = PushInOrbitalFrame(recordedPos, recordedBefore, recordedAfter),
                to = PushInOrbitalFrame(pos, before, after);
            if (from == Vector3.zero || to == Vector3.zero)
                return Quaternion.identity;
            Vector3 axis = Vector3.Cross(from, to);
            if (axis.magnitude < 1e-5f)
            {
                if (Vector3.Dot(from, to) > 0f)
                    return Quaternion.identity;
                axis = Vector3.Cross(from, Math.Abs(from.y) < 0.9f ? Vector3.up : Vector3.right); // straight back
            }
            return TrajectoryMath.PureAngleAxis(
                (float)(Math.Atan2(Vector3.Cross(from, to).magnitude, Vector3.Dot(from, to)) * 180.0 / Math.PI), axis);
        }

        private static Vector3 PushInOrbitalFrame(Vector3d pos, Vector3d before, Vector3d after)
        {
            Vector3d push = after - before;
            if (!(push.magnitude > 1e-3))
                return Vector3.zero;
            return TrajectoryMath.PureRotateVector(
                TrajectoryMath.PureInverse(TrajectoryMath.PureLookRotation(
                    (Vector3)(before / before.magnitude), (Vector3)(pos / pos.magnitude))),
                (Vector3)(push / push.magnitude));
        }

        /// <summary>True when a launch's burn bends the path too much more than the recorded one. Pure.</summary>
        internal static bool BendsTooFar(double burnTurnDeg, double recordedBurnTurnDeg)
            => !(burnTurnDeg <= recordedBurnTurnDeg + MaxExtraBurnTurnDeg);

        /// <summary>The one line a launch prints (the lanes match it): what its first leg and its burn do, or
        /// why it keeps the recorded look. A launch refused before its solve has no burn: NaN.
        /// <paramref name="thrustTurnDeg"/> is the size of <see cref="ThrustTurn"/>. Pure.</summary>
        internal static string FormatLaunchLine(
            string memberId, long window, string reason, double psiDeg, double burnUT, double burnTurnDeg, double burnDv,
            double thrustTurnDeg)
        {
            var ic = CultureInfo.InvariantCulture;
            return $"kept first leg: member={memberId} window={window.ToString(ic)} " +
                $"verdict={(reason == null ? "aimed" : "refused")} reason={reason ?? "none"} " +
                $"psi={psiDeg.ToString("F3", ic)} burnUT={burnUT.ToString("F1", ic)} " +
                $"burnTurn={burnTurnDeg.ToString("F2", ic)} burnDv={burnDv.ToString("F1", ic)} " +
                $"thrustTurn={thrustTurnDeg.ToString("F2", ic)}";
        }

        /// <summary>The one line a loop prints when it is built. <paramref name="refusedLaunches"/> of the
        /// first <see cref="LaunchesAskedAtBuild"/> launches of an aimed loop keep the recorded look;
        /// negative when the planets are not loaded to ask. <paramref name="keepsPlace"/>: why its arrival does
        /// not turn, null when it does. <paramref name="launch"/>: <c>in-place</c> (nothing moves), <c>hour</c>
        /// (<see cref="GroundLaunch"/>) or <c>early</c> (waits at the edge). Pure.</summary>
        internal static string FormatLoopLine(
            string missionName, string memberId, KeptFirstLeg leg, string reason, int refusedLaunches,
            string keepsPlace = null, string launch = "early")
        {
            var ic = CultureInfo.InvariantCulture;
            return $"kept first leg: mission='{missionName}' member={memberId} loop=" +
                $"{(reason == null ? "aimed" : "refused")} reason={reason ?? "none"} " +
                $"exitUT={leg.ExitUT.ToString("F1", ic)} burnUT={leg.BurnUT.ToString("F1", ic)} " +
                $"burnAt={leg.BurnTripFraction.ToString("F3", ic)} stayTurns={leg.StayTurns.ToString("F2", ic)} " +
                $"leftOut={(reason == null ? leg.LeftOutSeconds : 0.0).ToString("F1", ic)} " +
                $"orbits={leg.Orbits.Count.ToString(ic)}" +
                (reason != null ? " - today's look"
                    : " arrival=" + (keepsPlace ?? "turned") +
                        " launch=" + launch + " refusedLaunches=" +
                        (refusedLaunches < 0 ? "unknown" : refusedLaunches.ToString(ic)) +
                        "/" + LaunchesAskedAtBuild.ToString(ic));
        }
    }
}
