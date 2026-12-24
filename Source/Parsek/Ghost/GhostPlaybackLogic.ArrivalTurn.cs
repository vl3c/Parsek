using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The per-window ARRIVAL TURN source of a loop unit (W1 landings PR C, plan
        /// "C. Turn source plumbing"; design review R9). A looped re-aimed landing may turn its
        /// arrival by psi_N degrees in window N so the recorded touchdown spot comes round; the
        /// destination then has to turn psi_N / 360 of a day further before the in-SOI replay
        /// starts, so every clock reader adds <c>S_N = psi_N / 360 * T_rot</c> to the per-window
        /// arrival hold (<see cref="ApplyArrivalTurnToHold"/>). The source rides the
        /// <see cref="LoopUnit"/> so the span clock, the launch advance, the Missions countdown, KSC,
        /// the map / Tracking Station, the render manifest and the route clock all read psi_N from
        /// this one object; a reader that took psi from anywhere else could draw the arrival turned
        /// by one angle and time the hold for another, which lands off the recorded spot.
        ///
        /// <para>It carries what a cold build of the window needs (the transfer member id, its
        /// recorded segments and its re-aim cache key), and its change key is TEXT
        /// (<see cref="Token"/>: member id plus plan digest), never reference identity, because a
        /// unit is rebuilt whenever the committed set changes and a reference would read as a hold
        /// change on every rebuild.</para>
        ///
        /// <para>It answers the LAUNCH turn psiD_N too (<see cref="LaunchTurnDegrees"/>,
        /// plan-reaim-departure-restitch.md section 3): copy N flies with the launch planet psiD_N
        /// degrees further round than the untouched copy would have it. That is a launch
        /// psiD_N / 360 of its day later, which the clock takes as earlier by the rest of the day
        /// (<see cref="ComputePerLoopLaunchAdvanceSeconds"/>, the one place it is applied).
        /// The two answers are independent: an orbit arrival waits for no turn, so a unit that turns
        /// only its launch must keep answering 0 for the arrival.</para>
        ///
        /// <para>Only a landing-turn unit carries one, and a departure-turn unit while
        /// <see cref="Parsek.Reaim.OrbitDepartureTurn.IsSwitchOn"/> (<c>MissionLoopUnitBuilder.BuildWindowTurnSource</c>,
        /// answering from the re-aim resolver's cached window entry); every other unit carries null,
        /// so its clock is byte-identical. The answers are supplied at construction; a null answer,
        /// a 0, a NaN or an infinite angle is "no turn" and the clock is returned bit-equal.</para>
        /// </summary>
        internal sealed class ArrivalTurnSource
        {
            private readonly Func<long, double> turnDegreesForWindow;

            private readonly Func<long, double> launchTurnDegreesForWindow;

            private readonly HashSet<string> turnedRiderIds;

            internal ArrivalTurnSource(
                string memberId,
                IReadOnlyList<OrbitSegment> memberSegments,
                Parsek.Reaim.ReaimMemberKey memberKey,
                Func<long, double> turnDegreesForWindow,
                string targetBody = null,
                IReadOnlyList<string> turnedRiderIds = null,
                Func<long, double> launchTurnDegreesForWindow = null,
                bool unturnedLaunchIsAligned = false)
            {
                this.launchTurnDegreesForWindow = launchTurnDegreesForWindow;
                UnturnedLaunchIsAligned = unturnedLaunchIsAligned;
                MemberId = memberId;
                MemberSegments = memberSegments;
                MemberKey = memberKey;
                this.turnDegreesForWindow = turnDegreesForWindow;
                TargetBody = targetBody;
                if (turnedRiderIds != null && turnedRiderIds.Count > 0)
                {
                    this.turnedRiderIds = new HashSet<string>(StringComparer.Ordinal);
                    for (int r = 0; r < turnedRiderIds.Count; r++)
                        if (!string.IsNullOrEmpty(turnedRiderIds[r]))
                            this.turnedRiderIds.Add(turnedRiderIds[r]);
                }
                // The riders move no clock, so the change key stays the member's alone.
                Token = (memberId ?? "?") + "#"
                    + memberKey.Digest.ToString("x16", CultureInfo.InvariantCulture);
            }

            /// <summary>True for a pad-snapped unit: its launches already fall on whole launch-planet
            /// days, so a window with no launch turn launches at its nominal start, an advance of
            /// EXACTLY 0. The formula cannot say so: the displacement's remainder rounds to either
            /// side of a whole day, and a hair under one reads as a launch a day early.</summary>
            internal bool UnturnedLaunchIsAligned { get; }

            /// <summary>The landing's target body (the body a turned rider's orbit pieces are
            /// turned on); null when the source names none.</summary>
            internal string TargetBody { get; }

            /// <summary>The number of loop riders whose orbit pieces on the target follow the
            /// ship (todo REAIM-LANDING-DROPPED-STAGE-TURN).</summary>
            internal int TurnedRiderCount => turnedRiderIds?.Count ?? 0;

            /// <summary>True when the rider <paramref name="recordingId"/> was accepted by the
            /// landing-turn build (OrbitArrivalTurn.ClassifyLandingRider). Pure.</summary>
            internal bool IsTurnedRider(string recordingId)
                => turnedRiderIds != null && !string.IsNullOrEmpty(recordingId)
                    && turnedRiderIds.Contains(recordingId);

            /// <summary>The transfer member's recording id (the re-aim cache's member id).</summary>
            internal string MemberId { get; }

            /// <summary>The transfer member's recorded orbit segments (read-only).</summary>
            internal IReadOnlyList<OrbitSegment> MemberSegments { get; }

            /// <summary>The transfer member's re-aim cache key (eligibility and plan digest).</summary>
            internal Parsek.Reaim.ReaimMemberKey MemberKey { get; }

            /// <summary>The stable text change key: <c>memberId#digest</c>, InvariantCulture.</summary>
            internal string Token { get; }

            /// <summary>
            /// The arrival turn psi_N in degrees for window <paramref name="window"/>, or 0 when the
            /// source has no answer (no answer function, a negative window, a NaN or infinite
            /// answer). Never throws on a throwing answer: a throw is "no turn" for drawing and
            /// clock together.
            /// </summary>
            internal double TurnDegrees(long window) => Answer(turnDegreesForWindow, window);

            /// <summary>
            /// The launch turn psiD_N in degrees for window <paramref name="window"/>: how much
            /// further round its axis the launch planet is when copy N flies, positive with the
            /// planet's own spin. 0 on the same terms as <see cref="TurnDegrees"/>.
            /// </summary>
            internal double LaunchTurnDegrees(long window) => Answer(launchTurnDegreesForWindow, window);

            private static double Answer(Func<long, double> degreesForWindow, long window)
            {
                if (degreesForWindow == null || window < 0)
                    return 0.0;
                double psi;
                try
                {
                    psi = degreesForWindow(window);
                }
                catch (Exception)
                {
                    return 0.0;
                }
                if (double.IsNaN(psi) || double.IsInfinity(psi))
                    return 0.0;
                return psi;
            }
        }

        /// <summary>
        /// The body a loop rider's orbit pieces take the planet turn on in window
        /// <paramref name="window"/> (todo REAIM-LANDING-DROPPED-STAGE-TURN, owner ruling
        /// 2026-12-20 "Turn the stages with the ship"): the source's target when the build accepted
        /// <paramref name="riderRecordingId"/> and the window turns (a nonzero psi_N), null
        /// otherwise, so a declined, faithful or failed window draws the rider as today. Pure apart
        /// from the source's answer.
        /// </summary>
        internal static string ResolveLandingTurnRiderBody(
            ArrivalTurnSource source, string riderRecordingId, long window)
        {
            if (source == null || string.IsNullOrEmpty(source.TargetBody)
                || !source.IsTurnedRider(riderRecordingId))
                return null;
            return source.TurnDegrees(window) != 0.0 ? source.TargetBody : null;
        }

        /// <summary>
        /// The planet turn (seconds of longitude shift, the
        /// <see cref="TryResolveTailPlanetTurn"/> argument) for an orbit placement on
        /// <paramref name="bodyName"/> of a ghost stamped as a turned landing rider of
        /// <paramref name="riderBody"/>: owner ruling R4b's replay offset,
        /// <c>drawnUT - liveUT + bodyFixedShift</c> (the value <see cref="ResolveTailPlanetTurnSeconds"/>
        /// gives a ground-ending tail, so the two never add), for every orbit piece on the rider
        /// body; 0 for another body, an unstamped ghost (null body), a non-finite input or an
        /// offset under <see cref="TailPlanetTurnMinSeconds"/>. Pure.
        /// </summary>
        internal static double ResolveLandingRiderTurnSeconds(
            string riderBody, string bodyName, double drawnUT, double liveUT,
            double bodyFixedShiftSeconds = 0.0)
        {
            if (string.IsNullOrEmpty(riderBody)
                || !string.Equals(riderBody, bodyName, StringComparison.Ordinal))
                return 0.0;
            double offset = drawnUT - liveUT
                + (double.IsNaN(bodyFixedShiftSeconds) || double.IsInfinity(bodyFixedShiftSeconds)
                    ? 0.0 : bodyFixedShiftSeconds);
            if (double.IsNaN(offset) || double.IsInfinity(offset)
                || Math.Abs(offset) < TailPlanetTurnMinSeconds)
                return 0.0;
            return offset;
        }

        /// <summary>
        /// The engine's landing-rider stamp of one driven ghost (null body for every ghost that is
        /// not a turned rider this frame). A null state is a no-op.
        /// </summary>
        internal static void StampLandingTurnRider(GhostPlaybackState state, string riderBody, double liveUT)
        {
            if (state == null)
                return;
            state.landingTurnRiderBody = riderBody;
            state.landingTurnRiderLiveUT = riderBody != null ? liveUT : double.NaN;
        }

        /// <summary>
        /// The extra arrival wait for a turn of <paramref name="turnDegrees"/>:
        /// <c>psi / 360 * T_rot</c> seconds (signed). 0 for a zero turn or a degenerate period. Pure.
        /// </summary>
        internal static double ComputeArrivalTurnHoldSeconds(double turnDegrees, double rotationPeriod)
        {
            if (turnDegrees == 0.0 || double.IsNaN(turnDegrees) || double.IsInfinity(turnDegrees))
                return 0.0;
            if (double.IsNaN(rotationPeriod) || double.IsInfinity(rotationPeriod) || rotationPeriod <= 0.0)
                return 0.0;
            return turnDegrees / 360.0 * rotationPeriod;
        }

        /// <summary>
        /// The per-window arrival hold with the window's arrival turn:
        /// <c>W'_N = (W_N + S_N) mod T_rot</c>, <c>S_N = psi_N / 360 * T_rot</c>, in [0, T_rot).
        /// Returns <paramref name="perLoopHold"/> bit-equal when there is no source, the source
        /// gives no turn for <paramref name="window"/>, or the period is degenerate, so every unit
        /// without a turn keeps its clock. Pure apart from the source's answer.
        /// </summary>
        internal static double ApplyArrivalTurnToHold(
            double perLoopHold, ArrivalTurnSource source, long window, double rotationPeriod)
        {
            return source == null
                ? perLoopHold
                : TurnedHoldSeconds(perLoopHold, source.TurnDegrees(window), rotationPeriod);
        }

        /// <summary>A hold this close to 0 or to a whole target day is no hold: a turn that cancels the wait
        /// (<see cref="Parsek.Reaim.LandingAim"/>) rounds to either side of it, and a hair under a day would
        /// wait the whole day. Far under one physics frame of planet turn.</summary>
        internal const double TurnedHoldSnapSeconds = 1e-4;

        /// <summary><c>(W_N + psi / 360 * T_rot) mod T_rot</c> in [0, T_rot), 0 within
        /// <see cref="TurnedHoldSnapSeconds"/> of either end; <paramref name="perLoopHold"/> bit-equal for no
        /// turn or a degenerate period. Pure.</summary>
        internal static double TurnedHoldSeconds(double perLoopHold, double turnDegrees, double rotationPeriod)
        {
            double s = ComputeArrivalTurnHoldSeconds(turnDegrees, rotationPeriod);
            if (s == 0.0)
                return perLoopHold;
            double inner = ((perLoopHold + s) % rotationPeriod + rotationPeriod) % rotationPeriod;
            return inner < TurnedHoldSnapSeconds || rotationPeriod - inner < TurnedHoldSnapSeconds ? 0.0 : inner;
        }
    }
}
