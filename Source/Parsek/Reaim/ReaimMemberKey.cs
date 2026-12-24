using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// One re-aim loop member's cache token (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE): the member's
    /// recording id, whether it can be re-aimed at all under its unit's plan and schedule (a
    /// heliocentric leg in the transfer window), and the plan digest (<see cref="ReaimWindowDigest"/>)
    /// of everything a window build reads. Computed ONCE per member when its loop unit is built
    /// (<c>MissionLoopUnitBuilder</c>), carried on the unit, and handed to the resolver by every
    /// reader of that unit (the flight substitution, the map / Tracking Station orbit path, the span
    /// clock's S4 site-align offset, the route delivery clock and the render manifest), so a read is
    /// a dictionary lookup and every reader of one unit reads the same entry. A unit rebuild (the
    /// committed set or the missions changed) computes fresh tokens. Pure.
    /// </summary>
    internal readonly struct ReaimMemberKey
    {
        internal ReaimMemberKey(string memberId, bool eligible, ulong digest)
        {
            MemberId = memberId;
            Eligible = eligible;
            Digest = digest;
        }

        /// <summary>The member's recording id (null on the default token).</summary>
        internal string MemberId { get; }

        /// <summary>True when the member can be re-aimed: a supported plan, a valid schedule, an id,
        /// and a heliocentric leg in the transfer window. An ineligible member is never built.</summary>
        internal bool Eligible { get; }

        /// <summary>The plan digest of the member's segments, plan and schedule (0 when ineligible).</summary>
        internal ulong Digest { get; }

        /// <summary>
        /// The token for one member: the eligibility walk, then the digest of an eligible member. A
        /// row of a flight in several recordings (<see cref="ReaimFlightRows"/>) is asked with the whole flight. A
        /// loop unit computes it once per member per build; every other caller (a hand-built unit, an
        /// in-game test driving the resolver directly) pays it per call.
        /// </summary>
        internal static ReaimMemberKey Compute(
            string memberId,
            IReadOnlyList<OrbitSegment> memberSegments,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule)
        {
            memberSegments = ReaimFlightRows.BuiltFrom(plan.FlightRows, memberId, memberSegments);
            if (!IsEligible(memberId, memberSegments, plan, schedule))
                return new ReaimMemberKey(memberId, false, 0UL);
            return new ReaimMemberKey(
                memberId, true, ReaimWindowDigest.Compute(memberSegments, plan, schedule));
        }

        // The gates every reader runs before a window is looked up or built: a supported plan, a valid
        // schedule, a member id, and a heliocentric leg in the transfer window (a launch / arrival /
        // debris leg of a chained mission has nothing to re-aim - skip the Lambert solve entirely and
        // keep its faithful body-relative segments).
        private static bool IsEligible(
            string memberId,
            IReadOnlyList<OrbitSegment> memberSegments,
            ReaimMissionPlan plan,
            ReaimWindowPlanner.ReaimWindowSchedule schedule)
        {
            if (!plan.Supported || !schedule.Valid || string.IsNullOrEmpty(memberId))
                return false;
            return ReaimSegmentAssembler.HasHeliocentricLegInWindow(
                memberSegments, plan.CommonAncestor, plan.RecordedDepartureUT, plan.RecordedArrivalUT);
        }
    }
}
