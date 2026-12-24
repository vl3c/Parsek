using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    // The dry build of a trimmed route's loop unit (plan-route-loop-start-choice.md 3, T3): a
    // trim the route builder accepts is still refused when the loop it would run cannot be
    // built, or ends before a stop's dock, because such a route never delivers there and says
    // nothing about it. Read by the Trim window's rows and preview, by the apply and by a
    // trimmed create. Never asked for an untrimmed route.
    internal static partial class RouteTrimService
    {
        /// <summary>
        /// Null when the loop unit of <paramref name="scratch"/> (a route just built from
        /// <paramref name="tree"/>) builds and its span holds every stop's dock, the window
        /// <see cref="RouteLoopClock.IsDockUTInSpan"/> delivers in; otherwise
        /// <see cref="RouteTrimRefusals.LoopNotBuildable"/>, with one Info line saying which.
        /// The unit is built from the tree's own recordings with no body info: its members and
        /// span, the only things that can fail, do not depend on the bodies, and a build with
        /// them would leave this scratch route's station readings and launch commitments in the
        /// session stores. So an inter-body loop whose transfer cannot be re-aimed is not
        /// refused here: its unit builds and runs on the flat interval, trimmed or not. The
        /// pipeline's own lines are suppressed, and the caches BuildMission keeps on the route
        /// are put back, so the route's first real build derives and logs them.
        /// </summary>
        internal static string LoopUnitRefusal(RecordingTree tree, Route scratch, RouteTrimChoice trim)
        {
            if (tree?.Recordings == null || scratch == null)
                return RouteTrimRefusals.LoopNotBuildable;
            var committed = new List<Recording>(tree.Recordings.Values);
            bool built;
            GhostPlaybackLogic.LoopUnit unit;
            HashSet<string> autoExcluded = scratch.AutoExcludedNewIntervalKeys;
            string autoExcludeSignature = scratch.AutoExcludeTopologySignature;
            RouteIntermediateStopRender stopRender = scratch.IntermediateStopRenderCache;
            string stopRenderSignature = scratch.IntermediateStopRenderSignature;
            RouteStayCutPlan stayCutPlan = scratch.StayCutPlan;
            string stayCutPlanSignature = scratch.StayCutPlanSignature;
            string stayCutPlanMissingBody = scratch.StayCutPlanMissingBody;
            IReadOnlyList<GhostPlaybackLogic.LoopCut> stayLoopCuts = scratch.StayLoopCuts;
            using (ParsekLog.SuppressScope())
            {
                Mission mission = RouteBackingMission.BuildMission(scratch, 0.0);
                built = MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                    mission, new List<RecordingTree> { tree }, committed, LoopTiming.DefaultLoopIntervalSeconds,
                    null, ParsekSettings.LandingBodyAlignmentMode, false, out unit,
                    EffectiveState.CurrentSupersedesOrEmpty());
            }
            scratch.AutoExcludedNewIntervalKeys = autoExcluded;
            scratch.AutoExcludeTopologySignature = autoExcludeSignature;
            scratch.IntermediateStopRenderCache = stopRender;
            scratch.IntermediateStopRenderSignature = stopRenderSignature;
            scratch.StayCutPlan = stayCutPlan;
            scratch.StayCutPlanSignature = stayCutPlanSignature;
            scratch.StayCutPlanMissingBody = stayCutPlanMissingBody;
            scratch.StayLoopCuts = stayLoopCuts;
            double missedDockUT = built ? FirstDockOutsideSpan(scratch, unit) : double.NaN;
            if (built && double.IsNaN(missedDockUT))
                return null;
            ParsekLog.Info(Tag, $"Trim loop unit refused: tree={RouteIds.Short(tree.Id)} " +
                $"{RouteTrimChoice.Describe(trim)} built={(built ? "1" : "0")} " +
                (built
                    ? $"span={unit.SpanStartUT.ToString("R", IC)}..{unit.SpanEndUT.ToString("R", IC)} " +
                      $"dockOutsideSpan={missedDockUT.ToString("R", IC)}"
                    : $"excludedKeys={(scratch.ExcludedIntervalKeys?.Count ?? 0).ToString(IC)}"));
            return RouteTrimRefusals.LoopNotBuildable;
        }

        /// <summary>The first stop dock of <paramref name="route"/> outside the unit's span,
        /// or NaN when every dock is inside. A single-stop route's stop carries no dock UT of
        /// its own: the route-level one is that dock. Pure.</summary>
        internal static double FirstDockOutsideSpan(Route route, GhostPlaybackLogic.LoopUnit unit)
        {
            if (route.Stops != null && route.Stops.Count > 1)
            {
                for (int i = 0; i < route.Stops.Count; i++)
                    if (route.Stops[i] != null && !RouteLoopClock.IsDockUTInSpan(unit, route.Stops[i].RecordedDockUT))
                        return route.Stops[i].RecordedDockUT;
                return double.NaN;
            }
            return RouteLoopClock.IsDockUTInSpan(unit, route.RecordedDockUT) ? double.NaN : route.RecordedDockUT;
        }
    }
}
