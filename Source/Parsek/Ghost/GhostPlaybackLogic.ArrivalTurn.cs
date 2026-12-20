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
        /// <para>Only a landing-turn unit carries one (W1 landings PR E1,
        /// <c>MissionLoopUnitBuilder.BuildLandingArrivalTurnSource</c>, answering from the re-aim
        /// resolver's cached window entry); every other unit carries null, so its clock is
        /// byte-identical. The answer is supplied at construction; a null answer, a 0, a NaN or an
        /// infinite angle is "no turn" and the hold is returned bit-equal.</para>
        /// </summary>
        internal sealed class ArrivalTurnSource
        {
            private readonly Func<long, double> turnDegreesForWindow;

            internal ArrivalTurnSource(
                string memberId,
                IReadOnlyList<OrbitSegment> memberSegments,
                Parsek.Reaim.ReaimMemberKey memberKey,
                Func<long, double> turnDegreesForWindow)
            {
                MemberId = memberId;
                MemberSegments = memberSegments;
                MemberKey = memberKey;
                this.turnDegreesForWindow = turnDegreesForWindow;
                Token = (memberId ?? "?") + "#"
                    + memberKey.Digest.ToString("x16", CultureInfo.InvariantCulture);
            }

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
            internal double TurnDegrees(long window)
            {
                if (turnDegreesForWindow == null || window < 0)
                    return 0.0;
                double psi;
                try
                {
                    psi = turnDegreesForWindow(window);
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
            if (source == null)
                return perLoopHold;
            double s = ComputeArrivalTurnHoldSeconds(source.TurnDegrees(window), rotationPeriod);
            if (s == 0.0)
                return perLoopHold;
            double inner = (perLoopHold + s) % rotationPeriod;
            return (inner + rotationPeriod) % rotationPeriod;
        }
    }
}
