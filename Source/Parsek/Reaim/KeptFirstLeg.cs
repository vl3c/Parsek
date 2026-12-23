using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    /// <summary>
    /// The part of a flight's Sun coast that is flown as recorded before its transfer burn (plan
    /// docs/dev/plans/plan-reaim-two-arc-trips.md): the Sun orbits from the launch planet's edge to the
    /// burn. Every launch turns them about the pole with the launch planet's direction of travel
    /// (<see cref="TurnDegrees"/>) and solves only the arc after the burn. The plan's
    /// <c>RecordedDepartureUT</c> is then the burn, not the edge. Immutable. Null on every other plan.
    /// </summary>
    internal sealed class KeptFirstLeg
    {
        /// <summary>Off until step 3 of the plan: a flight with a burn round the Sun keeps today's look,
        /// bit for bit.</summary>
        internal const bool Switch = false;

        /// <summary>Test-only: turns it on.</summary>
        internal static bool OnForTesting;

        /// <summary>The kept leg turns the launch side, so it needs the departure turn too.</summary>
        internal static bool IsOn => (Switch || OnForTesting) && OrbitDepartureTurn.IsSwitchOn;

        /// <summary>A burn later than this share of the trip (whole turns of the stay left out) refuses the
        /// loop: the short last arc cannot make up for where the target is.</summary>
        internal const double MaxBurnTripFraction = 0.8;

        /// <summary>A launch whose burn turns the path this much more than the recorded burn did is
        /// refused, degrees.</summary>
        internal const double MaxExtraBurnTurnDeg = 30.0;

        // Whole loop, known when it is built.
        internal const string ReasonBurnLate = "burn-late";
        internal const string ReasonWholeTurn = "stay-of-a-turn";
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

        /// <summary>The recorded instant the solved arc starts: the end of the transfer burn.</summary>
        internal double BurnUT { get; }

        /// <summary>The recorded target sphere entry.</summary>
        internal double ArrivalUT { get; }

        /// <summary>The longest stay on one of the orbits, in turns of it.</summary>
        internal double StayTurns { get; }

        /// <summary>True when the flight never touches the launch planet's ground or air. Nothing there has
        /// to line up with the planet's spin, so the launch does not move and nothing waits: the recorded
        /// samples take the turn themselves (<see cref="LaunchSideTurn"/>).</summary>
        internal bool TurnsInPlace { get; }

        /// <summary>How long the whole turns of the stay took, seconds.</summary>
        private readonly double wholeTurnSeconds;

        private KeptFirstLeg(IReadOnlyList<OrbitSegment> orbits, double exitUT, double burnUT, double arrivalUT,
            double stayTurns, double wholeTurnSeconds, bool turnsInPlace)
        {
            Orbits = orbits;
            ExitUT = exitUT;
            BurnUT = burnUT;
            ArrivalUT = arrivalUT;
            StayTurns = stayTurns;
            this.wholeTurnSeconds = wholeTurnSeconds;
            TurnsInPlace = turnsInPlace;
        }

        internal KeptFirstLeg InPlace(bool turnsInPlace)
            => new KeptFirstLeg(Orbits, ExitUT, BurnUT, ArrivalUT, StayTurns, wholeTurnSeconds, turnsInPlace);

        /// <summary>Where in the trip the burn was, 0 at the launch planet's edge, 1 at the target's. Whole
        /// turns round the Sun bring the ship back to where it was, so they are no part of the trip.</summary>
        internal double BurnTripFraction
            => (BurnUT - ExitUT - wholeTurnSeconds) / (ArrivalUT - ExitUT - wholeTurnSeconds);

        /// <summary>
        /// The kept leg of <paramref name="sorted"/> between its first Sun segment
        /// (<paramref name="firstSun"/>) and the transfer run (<paramref name="runStart"/>); null when the
        /// ship was not on <paramref name="sun"/> orbits all that time, or no whole orbit is left. Pieces of
        /// one orbit are joined. Pure.
        /// </summary>
        internal static KeptFirstLeg From(
            IReadOnlyList<OrbitSegment> sorted, int firstSun, int runStart, double arrivalUT, string sun, double sunMu)
        {
            double exit = sorted[firstSun].startUT, burn = sorted[runStart].startUT;
            if (!(burn > exit) || !(arrivalUT > burn))
                return null;
            var orbits = new List<OrbitSegment>();
            for (int i = firstSun; i < runStart; i++)
            {
                OrbitSegment s = sorted[i];
                if (!string.Equals(s.bodyName, sun, StringComparison.Ordinal))
                    return null;
                if (orbits.Count > 0
                    && TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(orbits[orbits.Count - 1], s))
                    continue;
                if (s.startUT < burn)
                    orbits.Add(s);
            }
            if (orbits.Count == 0)
                return null;
            double turns = 0.0, whole = 0.0;
            for (int i = 0; i < orbits.Count; i++)
            {
                OrbitSegment o = orbits[i];
                o.endUT = i + 1 < orbits.Count ? orbits[i + 1].startUT : burn;
                orbits[i] = o;
                double period = ReaimLoiterCompressor.OrbitalPeriod(o.semiMajorAxis, sunMu);
                if (!(period > 0.0))
                    return null;
                double flown = (o.endUT - o.startUT) / period;
                turns = Math.Max(turns, flown);
                whole += Math.Floor(flown) * period;
            }
            return new KeptFirstLeg(orbits, exit, burn, arrivalUT, turns, whole, false);
        }

        /// <summary>
        /// Why a loop's launches cannot be aimed from the burn, null when they can: a late burn, an arrival
        /// that may not turn (<c>arrival-</c> and its reason; a landing waits for step 4 of the plan), a stay
        /// of a whole turn or more (step 4 too), a flight that starts at a moon, a loiter cut inside the
        /// stay, a launch side that cannot turn (<c>launch-</c> and its reason). Pure.
        /// </summary>
        internal static string DecideLoop(
            in ReaimMissionPlan plan, bool launchesFromMoon, double firstCutEndInStay)
        {
            KeptFirstLeg leg = plan.KeptLeg;
            if (!(leg.BurnTripFraction <= MaxBurnTripFraction))
                return ReasonBurnLate;
            if (!plan.OrbitArrivalTurnEligible)
                return "arrival-" + (plan.OrbitArrivalTurnDecline ?? "not-decided");
            if (!(leg.StayTurns < 1.0))
                return ReasonWholeTurn;
            if (launchesFromMoon)
                return ReasonLaunchMoon;
            if (!double.IsNaN(firstCutEndInStay))
                return ReasonCutInStay;
            return plan.DepartureTurnEligible ? null : "launch-" + (plan.DepartureTurnDecline ?? "not-decided");
        }

        /// <summary>
        /// How far a launch's first leg turns about the pole: the launch planet's direction of travel at the
        /// live exit minus that at the recorded one, so the ship leaves the planet's edge with the recorded
        /// speed and heading relative to the planet's own. False when either has no direction. Pure.
        /// </summary>
        internal static bool TurnDegrees(Vector3d liveVelocity, Vector3d recordedVelocity, out double psiDeg)
        {
            psiDeg = 0.0;
            if (!OrbitArrivalTurn.TryBearing(liveVelocity, out double live, out _)
                || !OrbitArrivalTurn.TryBearing(recordedVelocity, out double recorded, out _))
                return false;
            psiDeg = OrbitArrivalTurn.Wrap180(live - recorded);
            return true;
        }

        /// <summary>The bend of the path at a burn from <paramref name="before"/> to
        /// <paramref name="after"/>, degrees. Pure.</summary>
        internal static double BendDegrees(Vector3d before, Vector3d after)
            => Math.Atan2(Vector3d.Cross(before, after).magnitude, Vector3d.Dot(before, after)) * 180.0 / Math.PI;

        /// <summary>True when a launch's burn bends the path too much more than the recorded one. Pure.</summary>
        internal static bool BendsTooFar(double burnTurnDeg, double recordedBurnTurnDeg)
            => !(burnTurnDeg <= recordedBurnTurnDeg + MaxExtraBurnTurnDeg);

        /// <summary>The one line a launch prints (the lanes match it): what its first leg and its burn do, or
        /// why it keeps the recorded look. A launch refused before its solve has no burn: NaN. Pure.</summary>
        internal static string FormatLaunchLine(
            string memberId, long window, string reason, double psiDeg, double burnUT, double burnTurnDeg, double burnDv)
        {
            var ic = CultureInfo.InvariantCulture;
            return $"kept first leg: member={memberId} window={window.ToString(ic)} " +
                $"verdict={(reason == null ? "aimed" : "refused")} reason={reason ?? "none"} " +
                $"psi={psiDeg.ToString("F3", ic)} burnUT={burnUT.ToString("F1", ic)} " +
                $"burnTurn={burnTurnDeg.ToString("F2", ic)} burnDv={burnDv.ToString("F1", ic)}";
        }

        /// <summary>The one line a loop prints when it is built. Pure.</summary>
        internal static string FormatLoopLine(string missionName, string memberId, KeptFirstLeg leg, string reason)
        {
            var ic = CultureInfo.InvariantCulture;
            return $"kept first leg: mission='{missionName}' member={memberId} loop=" +
                $"{(reason == null ? "aimed" : "refused")} reason={reason ?? "none"} " +
                $"exitUT={leg.ExitUT.ToString("F1", ic)} burnUT={leg.BurnUT.ToString("F1", ic)} " +
                $"burnAt={leg.BurnTripFraction.ToString("F3", ic)} stayTurns={leg.StayTurns.ToString("F2", ic)} " +
                $"orbits={leg.Orbits.Count.ToString(ic)}" +
                (reason == null ? (leg.TurnsInPlace ? " launch=in-place" : " launch=early") : " - today's look");
        }
    }
}
