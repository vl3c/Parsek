using System;
using System.Globalization;

namespace Parsek.Reaim
{
    /// <summary>How one window of a looped direct landing gets its landing place under it.</summary>
    internal enum LandingWay
    {
        /// <summary>The ship waits at the edge of the target's sphere until the place comes round.</summary>
        WaitAtEdge = 0,
        /// <summary>No wait: the recorded way in is turned to its landing place and the path round the Sun
        /// ends where it begins.</summary>
        AimedAtTurnedEntry = 1,
        /// <summary>No wait: the way in is turned to its landing place. The path round the Sun would have to
        /// pass through the planet to reach its beginning, so it ends where it meets the edge and the ship
        /// jumps from there.</summary>
        JumpsAtEdge = 2,
        /// <summary>The same, with a path round the Sun that could only be solved to the planet's centre.</summary>
        JumpsFromCentre = 3,
        /// <summary>The same, on a window with no new path round the Sun at all: the recorded one is drawn.</summary>
        KeepsRecordedPath = 4,
    }

    /// <summary>
    /// The rule for a direct landing on a target that turns too slowly to be waited or aimed for
    /// (docs/dev/route-and-loop-rules.md, "A turned way in"; owner, 2026-12-23): the recorded way in is
    /// turned about the target's axis until it ends on its landing place, so nothing waits. The body-fixed
    /// descent replays on its recorded ground whatever the turn; what has to agree is the angle of the
    /// drawn way in and the wait of the clock, <c>W' = (W_N + psi / 360 * day) mod day</c>
    /// (<see cref="GhostPlaybackLogic.ApplyArrivalTurnToHold"/>). <see cref="GroundTurnDegrees"/> is the
    /// psi that makes W' zero. Pure.
    /// </summary>
    internal static class LandingAim
    {
        /// <summary>The most extra delta-v an aimed arrival may cost over the window's own path, in m/s; a
        /// window above it turns its way in instead. The value of the supply route simulator, not yet the
        /// owner's (open).</summary>
        internal const double MaxAimExtraMetersPerSecond = 100.0;

        /// <summary>A target whose day is longer than this always turns its way in: its landing place can be
        /// weeks away, so neither a wait nor an aimed arrival is asked for (owner, 2026-12-23, "Moho turns too
        /// slowly for it"). 24 hours, the longest wait the rules allow.</summary>
        internal const double SlowTargetDaySeconds = 86400.0;

        /// <summary>The clock terms the turned way in has to cancel, stamped on the plan by the loop unit's
        /// build: the unit's first arrival hold, its cadence and the target's day. A default value (no day)
        /// is a unit whose windows wait.</summary>
        internal struct HoldTerms
        {
            public double FirstHoldSeconds;
            public double CadenceSeconds;
            public double TargetDaySeconds;

            internal bool Usable
                => FirstHoldSeconds > 0.0 && TargetDaySeconds > 0.0 && !double.IsInfinity(TargetDaySeconds)
                    && !double.IsNaN(CadenceSeconds) && !double.IsInfinity(CadenceSeconds);

            /// <summary>Every window turns its way in (<see cref="SlowTargetDaySeconds"/>).</summary>
            internal bool EveryWindowTurns => Usable && TargetDaySeconds > SlowTargetDaySeconds;

            /// <summary>The unturned arrival's wait at the edge in window <paramref name="window"/>, by the
            /// clock's own formula.</summary>
            internal double HoldSeconds(long window)
                => GhostPlaybackLogic.ComputePerLoopArrivalHoldSeconds(
                    FirstHoldSeconds, window, CadenceSeconds, TargetDaySeconds);

            /// <summary>The turn (<see cref="GroundTurnDegrees"/>) that leaves window <paramref name="window"/>
            /// no wait.</summary>
            internal double GroundTurn(long window)
                => GroundTurnDegrees(HoldSeconds(window), TargetDaySeconds);

            /// <summary>The wait of an arrival turned by <paramref name="psiDeg"/>.</summary>
            internal double HoldSeconds(long window, double psiDeg)
                => GhostPlaybackLogic.TurnedHoldSeconds(HoldSeconds(window), psiDeg, TargetDaySeconds);
        }

        /// <summary>The turn (degrees, (-180, 180]) that needs no wait in a window whose unturned arrival
        /// would wait <paramref name="holdSeconds"/>: the target stands that much short of the landing place,
        /// so the way in turns back by it.</summary>
        internal static double GroundTurnDegrees(double holdSeconds, double targetDaySeconds)
        {
            if (!(targetDaySeconds > 0.0) || double.IsInfinity(targetDaySeconds)
                || double.IsNaN(holdSeconds) || double.IsInfinity(holdSeconds))
                return 0.0;
            return OrbitArrivalTurn.Wrap180(-360.0 * holdSeconds / targetDaySeconds);
        }

        /// <summary>What a trip costs at one end: from (or into) a circular orbit just over the ground of a
        /// body, given the speed relative to it far away. A flight aimed from a burn round the Sun starts at no
        /// body (<paramref name="mu"/> or <paramref name="radius"/> not positive): the change of speed itself.</summary>
        internal static double BurnMetersPerSecond(double vInfinity, double mu, double radius)
        {
            if (!(mu > 0.0) || !(radius > 0.0))
                return vInfinity;
            return Math.Sqrt(vInfinity * vInfinity + 2.0 * mu / radius) - Math.Sqrt(mu / radius);
        }

        /// <summary>One end of a trip, for <see cref="BurnMetersPerSecond"/>.</summary>
        internal struct End
        {
            public double Mu;
            public double Radius;
        }

        /// <summary>
        /// How much more the window's path costs when it arrives <paramref name="laterSeconds"/> later, so
        /// that the landing place has come round by itself: both paths from the ship's start to the target's
        /// centre. Positive infinity when either cannot be solved, which reads as too dear.
        /// </summary>
        internal static double ExtraCostOfArrivingLater(
            in OrbitArrivalTurn.ShellInputs i, Func<double, Vector3d> targetVelocityAtUT,
            double laterSeconds, End launch, End target)
        {
            if (laterSeconds == 0.0)
                return 0.0;
            if (i.TargetPositionAtUT == null || targetVelocityAtUT == null
                || !TryCost(i, i.TofSeconds, i.TargetPos, i.TargetVel, launch, target, out double now))
                return double.PositiveInfinity;
            double at = i.DepartureUT + i.TofSeconds + laterSeconds;
            return TryCost(i, i.TofSeconds + laterSeconds, i.TargetPositionAtUT(at), targetVelocityAtUT(at),
                    launch, target, out double later)
                ? later - now
                : double.PositiveInfinity;
        }

        private static bool TryCost(in OrbitArrivalTurn.ShellInputs i, double tof, Vector3d targetPos,
            Vector3d targetVel, End launch, End target, out double cost)
        {
            cost = double.PositiveInfinity;
            if (i.Solver == null || !(tof > 0.0)
                || !i.Solver.Solve(i.Mu, i.R1, targetPos, tof, i.Prograde,
                    Vector3d.Cross(i.R1, i.LaunchVelocity), out Vector3d v1, out Vector3d v2))
                return false;
            cost = BurnMetersPerSecond((v1 - i.LaunchVelocity).magnitude, launch.Mu, launch.Radius)
                + BurnMetersPerSecond((v2 - targetVel).magnitude, target.Mu, target.Radius);
            return !double.IsNaN(cost) && !double.IsInfinity(cost);
        }

        /// <summary>What <see cref="DecideWindow"/> settled for one window. A default value (NaN turn, no
        /// <see cref="TurnsTheWayIn"/>) is a unit without <see cref="HoldTerms"/>.</summary>
        internal struct Window
        {
            /// <summary>The way in is turned by <see cref="PsiDeg"/> and nothing waits.</summary>
            public bool TurnsTheWayIn;
            /// <summary>The turn of the way in on such a window.</summary>
            public double PsiDeg;
            /// <summary>The wait at the edge of the arrival solved to meet its own path.</summary>
            public double WaitSeconds;
            /// <summary><see cref="ExtraCostOfArrivingLater"/> by that wait.</summary>
            public double AimCost;
        }

        /// <summary>
        /// Whether window <paramref name="window"/> turns its way in to the ground: on a slow target always;
        /// else when its path round the Sun could not be solved to the edge at all, or arriving when the place
        /// has come round would cost more than <see cref="MaxAimExtraMetersPerSecond"/>. Every other window
        /// waits at the edge. <paramref name="met"/> is the window's arrival solved to meet its own path
        /// (not turned: it has none).
        /// </summary>
        internal static Window DecideWindow(in HoldTerms hold, long window, bool met, double metPsiDeg,
            in OrbitArrivalTurn.ShellInputs inputs, Func<double, Vector3d> targetVelocityAtUT, End launch, End target)
        {
            var w = new Window { PsiDeg = double.NaN, WaitSeconds = double.NaN, AimCost = double.NaN };
            if (!hold.Usable)
                return w;
            w.WaitSeconds = met ? hold.HoldSeconds(window, metPsiDeg) : hold.HoldSeconds(window);
            w.AimCost = ExtraCostOfArrivingLater(inputs, targetVelocityAtUT, w.WaitSeconds, launch, target);
            w.TurnsTheWayIn = hold.EveryWindowTurns || !met || !(w.AimCost <= MaxAimExtraMetersPerSecond);
            if (w.TurnsTheWayIn)
                w.PsiDeg = hold.GroundTurn(window);
            return w;
        }

        /// <summary>True when the path to the turned way in bends out of its plane much more than the window's
        /// own path does (both as <see cref="OrbitArrivalTurn.LargestCorner(double,double,double)"/>): the
        /// solver then crosses the planets' plane steeply only to come in from the wanted side, and the jump
        /// at the edge is the smaller fault. A window with no path of its own takes any.</summary>
        internal static bool IsTooSteep(double cornerDeg, bool met, double metCornerDeg)
            => met && cornerDeg > metCornerDeg + OrbitArrivalTurn.KeepOneArcDeg;

        /// <summary>The angle left between the path's direction at the edge and the turned way in, in
        /// degrees; NaN when there is no solved path.</summary>
        internal static double CornerDegrees(Vector3d entryVel, double psiDeg, Vector3d arrivalVinf)
            => OrbitDepartureTurn.AngleDeg(OrbitArrivalTurn.RotateAboutPole(entryVel, psiDeg), arrivalVinf);

        /// <summary>The words of <see cref="FormatLine"/>'s <c>way=</c>.</summary>
        internal static string Name(LandingWay way)
        {
            switch (way)
            {
                case LandingWay.AimedAtTurnedEntry: return "turned-way-in";
                case LandingWay.JumpsAtEdge: return "turned-way-in-edge-jump";
                case LandingWay.JumpsFromCentre: return "turned-way-in-centre-leg";
                case LandingWay.KeepsRecordedPath: return "turned-way-in-recorded-leg";
                default: return "edge-wait";
            }
        }

        /// <summary>The one line per window that says how its landing place is met: the way, the turn of the
        /// way in, the wait it leaves at the edge, what aiming the arrival would have cost, the corner at the
        /// edge and, on a window whose path could not reach the turned way in, why.</summary>
        internal static string FormatLine(string memberId, long window, LandingWay way, double psiDeg,
            double waitSeconds, double aimCost, double cornerDeg, string why)
        {
            var ic = CultureInfo.InvariantCulture;
            return "landing place: member=" + memberId + " window=" + window.ToString(ic)
                + " way=" + Name(way) + " psi=" + psiDeg.ToString("F3", ic)
                + " wait=" + waitSeconds.ToString("F1", ic)
                + " aimCost=" + aimCost.ToString("F1", ic)
                + " corner=" + cornerDeg.ToString("F1", ic)
                + (string.IsNullOrEmpty(why) ? "" : " why=" + why);
        }
    }
}
