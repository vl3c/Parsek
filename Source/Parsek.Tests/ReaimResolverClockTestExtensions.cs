using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek.Tests
{
    /// <summary>
    /// Lets a test that holds a bare window schedule (no loop unit, so no launch hold) name the window by
    /// a live UT: the plain cycle clock, which <see cref="GhostPlaybackLogic.ResolveReaimWindow"/> equals
    /// on such a unit (<see cref="ReaimWindowForCopyTests"/>).
    /// </summary>
    internal static class ReaimResolverClockTestExtensions
    {
        internal static long PlainWindow(double anchor, double spanStart, double spanEnd, double cadence, double ut)
            => GhostPlaybackLogic.TryComputeSpanLoopUT(
                ut, anchor, spanStart, spanEnd, cadence, out double _, out long cycle, out bool _) ? cycle : -1;

        internal static bool TryResolveWindowSegments(
            this ReaimPlaybackResolver resolver, string memberId, IReadOnlyList<OrbitSegment> segments,
            ReaimMissionPlan plan, ReaimWindowPlanner.ReaimWindowSchedule schedule,
            double anchor, double spanStart, double spanEnd, double cadence, double ut,
            out List<OrbitSegment> resolved, out long windowIndex)
            => resolver.TryResolveWindowSegments(memberId, segments, plan, schedule,
                PlainWindow(anchor, spanStart, spanEnd, cadence, ut), out resolved, out windowIndex);

        internal static bool TryResolveWindowSegments(
            this ReaimPlaybackResolver resolver, in ReaimMemberKey member, IReadOnlyList<OrbitSegment> segments,
            ReaimMissionPlan plan, ReaimWindowPlanner.ReaimWindowSchedule schedule,
            double anchor, double spanStart, double spanEnd, double cadence, double ut,
            out List<OrbitSegment> resolved, out long windowIndex)
            => resolver.TryResolveWindowSegments(member, segments, plan, schedule,
                PlainWindow(anchor, spanStart, spanEnd, cadence, ut), out resolved, out windowIndex);

        internal static IPlaybackTrajectory ResolveForFrame(
            this ReaimPlaybackResolver resolver, in ReaimMemberKey member, IPlaybackTrajectory inner,
            ReaimMissionPlan plan, ReaimWindowPlanner.ReaimWindowSchedule schedule,
            double anchor, double spanStart, double spanEnd, double cadence, double ut, out long windowIndex)
            => resolver.ResolveForFrame(member, inner, plan, schedule,
                PlainWindow(anchor, spanStart, spanEnd, cadence, ut), out windowIndex);

        internal static IPlaybackTrajectory ResolvePieceForFrame(
            this ReaimPlaybackResolver resolver, in ReaimMemberKey transfer, IReadOnlyList<OrbitSegment> segments,
            IPlaybackTrajectory piece, ReaimMissionPlan plan, ReaimWindowPlanner.ReaimWindowSchedule schedule,
            double anchor, double spanStart, double spanEnd, double cadence, double ut, out long windowIndex)
            => resolver.ResolvePieceForFrame(transfer, segments, piece, plan, schedule,
                PlainWindow(anchor, spanStart, spanEnd, cadence, ut), out windowIndex);

        internal static bool TryResolvePieceWindowSegments(
            this ReaimPlaybackResolver resolver, in ReaimMemberKey transfer, IReadOnlyList<OrbitSegment> segments,
            string pieceId, ReaimMissionPlan plan, ReaimWindowPlanner.ReaimWindowSchedule schedule,
            double anchor, double spanStart, double spanEnd, double cadence, double ut,
            out List<OrbitSegment> resolved, out long windowIndex)
            => resolver.TryResolvePieceWindowSegments(transfer, segments, pieceId, plan, schedule,
                PlainWindow(anchor, spanStart, spanEnd, cadence, ut), out resolved, out windowIndex);
    }
}
