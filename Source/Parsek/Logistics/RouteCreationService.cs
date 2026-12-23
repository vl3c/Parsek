using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The ONE production funnel that turns a <see cref="RouteCandidate"/> into a
    /// stored, Paused <see cref="Route"/>: build through
    /// <see cref="RouteBuilder.BuildRoute"/>, store through
    /// <see cref="RouteStore.AddRoute"/>, then run the design-§0.6 mutual-exclusion
    /// manual-loop clear (<see cref="RouteTreeGuard.ForceClearManualLoopForRoute"/>).
    ///
    /// <para><b>Why it exists.</b> Before the logistics seam verbs landed, that
    /// three-call sequence lived inline in
    /// <c>LogisticsWindowUI.CreateRouteFromCandidate</c> - a PRIVATE instance method
    /// on a UI window, so nothing outside the window could create a route the way a
    /// player does. The <c>RouteCommand action=create</c> seam verb needs exactly that
    /// path (a driven lane that re-derived build+add would certify a sequence no
    /// player performs), so the sequence moved here and the window calls it. The
    /// window keeps everything that is genuinely presentation - the interval resolve,
    /// the "manual loop turned off" toast, its own grep-stable
    /// <c>Logistics: Create Route from candidate ...</c> Info line - and the caller
    /// gets <see cref="RouteCreateOutcome.ManualLoopsCleared"/> back so that toast
    /// decision is unchanged.</para>
    ///
    /// <para><b>Deliberately not folded in:</b> the interval. Both UI paths resolve
    /// their default through <c>RouteCreationDialog.ComputeRootToUndockSpan</c> and
    /// the seam verb accepts an explicit override, so the interval is an INPUT here
    /// and this file never picks one - that keeps a single builder call shape and
    /// leaves "what interval does a create get" owned by exactly one helper.</para>
    /// </summary>
    internal static class RouteCreationService
    {
        private const string Tag = "Route";

        /// <summary>Reject reason when the candidate / analysis / tree is null.</summary>
        internal const string NullCandidateReason = "null-candidate";

        /// <summary>Result of <see cref="CreatePausedFromCandidate"/>.</summary>
        internal struct RouteCreateOutcome
        {
            /// <summary>The stored route, or null when the builder rejected.</summary>
            internal Route Route;

            /// <summary>The builder's reject reason (verbatim) when <see cref="Route"/>
            /// is null; null on success.</summary>
            internal string RejectReason;

            /// <summary>How many manual loops the mutual-exclusion guard turned off on the
            /// route's OWN tree(s). The caller decides whether to surface that (the window
            /// toasts).</summary>
            internal int ManualLoopsCleared;

            /// <summary>The names of partner missions (on another tree, reaching the route's
            /// tree through an included partner journey) whose loop the guard turned off.
            /// Never null on success; the window toasts each by its own name.</summary>
            internal List<string> PartnerMissionsCleared;

            /// <summary>The interval that was handed to the builder (echoed so a
            /// caller can report it without recomputing).</summary>
            internal double IntervalSeconds;

            /// <summary>With a trim choice the analysis refused: the analysis reason
            /// (<see cref="RouteAnalysisResult.TrimRefusalReason"/>, else its status), or the
            /// loop refusal (<see cref="RouteTrimRefusals.LoopNotBuildable"/>), behind
            /// <see cref="RejectReason"/> = <see cref="RouteTrimRefusals.NotEligible"/>.</summary>
            internal string TrimRefusalDetail;
        }

        /// <summary>
        /// Build + store a PAUSED route from <paramref name="candidate"/>, then clear
        /// any manual loop on its source tree(s). Created Paused (never Active) for
        /// the window's stated reason: the operator verifies with Send Once before
        /// turning on periodic dispatch, and an <c>activate</c> is a separate,
        /// explicit act.
        /// </summary>
        /// <param name="candidate">The eligible candidate (tree + analysis).</param>
        /// <param name="name">Route name, or null/empty for the default: the source
        /// mission's name, numbered "Name [2]" against the stored routes
        /// (<see cref="ResolveDefaultName"/>).</param>
        /// <param name="intervalSeconds">Dispatch interval handed to the builder; it is
        /// snapped to <c>N * TransitDuration</c> there.</param>
        /// <param name="mode">The game mode (logged by the builder).</param>
        /// <param name="currentUT">Live UT for the manual-loop clear.</param>
        /// <param name="trim">Optional loop trim (plan-route-loop-start-choice.md 2.1, R10):
        /// null or a Default choice builds exactly today's route. Otherwise the tree is
        /// analysed for the choice and built trimmed; the cadence multiplier N is the one
        /// <paramref name="intervalSeconds"/> gives on the untrimmed span, so the route
        /// equals an untrimmed create followed by a trim. A refused choice rejects
        /// <see cref="RouteTrimRefusals.NotEligible"/>.</param>
        internal static RouteCreateOutcome CreatePausedFromCandidate(
            RouteCandidate candidate,
            string name,
            double intervalSeconds,
            Game.Modes mode,
            double currentUT,
            RouteTrimChoice trim = null)
        {
            if (candidate == null || candidate.Analysis == null || candidate.Tree == null)
            {
                ParsekLog.Warn(Tag,
                    "CreatePausedFromCandidate: null candidate/analysis/tree, ignored");
                return new RouteCreateOutcome
                {
                    RejectReason = NullCandidateReason,
                    IntervalSeconds = intervalSeconds
                };
            }

            if (string.IsNullOrEmpty(name))
            {
                name = ResolveDefaultName(candidate, out bool fromMission, out int existingCount);
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "CreatePausedFromCandidate default name tree={0} source={1} existingRoutes={2} name='{3}'",
                    RouteIds.Short(candidate.Tree.Id),
                    fromMission ? "mission" : "fallback-from-to",
                    existingCount, name ?? string.Empty));
            }

            RouteAnalysisResult analysis = candidate.Analysis;
            double builderInterval = intervalSeconds;
            bool trimmed = !RouteTrimChoice.IsDefaultChoice(trim);
            if (!trimmed && candidate.OfferedTrim != null)
            {
                ParsekLog.Warn(Tag, "CreatePausedFromCandidate rejected tree=" + RouteIds.Short(candidate.Tree.Id) +
                    " reason=" + RouteTrimRefusals.NotEligible + ": only a part of this flight can be a route and no part was named");
                return new RouteCreateOutcome
                {
                    RejectReason = RouteTrimRefusals.NotEligible,
                    TrimRefusalDetail = RouteTrimRefusals.NotEligible,
                    IntervalSeconds = intervalSeconds
                };
            }
            if (trimmed)
            {
                analysis = RouteAnalysisEngine.AnalyzeTree(candidate.Tree, RouteAnalysisLogMode.Diagnostic, trim);
                if (analysis == null || !analysis.IsEligible)
                {
                    string detail = analysis == null ? "<null>"
                        : (string.IsNullOrEmpty(analysis.TrimRefusalReason) ? analysis.Status.ToString() : analysis.TrimRefusalReason);
                    ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                        "CreatePausedFromCandidate rejected tree={0} {1} reason={2} detail={3}",
                        RouteIds.Short(candidate.Tree.Id), RouteTrimChoice.Describe(trim),
                        RouteTrimRefusals.NotEligible, detail));
                    return new RouteCreateOutcome
                    {
                        RejectReason = RouteTrimRefusals.NotEligible,
                        TrimRefusalDetail = detail,
                        IntervalSeconds = intervalSeconds
                    };
                }
                builderInterval = TrimmedInterval(candidate.Analysis, analysis, candidate.Tree, intervalSeconds);
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "CreatePausedFromCandidate trimmed tree={0} {1} requestedInterval={2}s builderInterval={3}s",
                    RouteIds.Short(candidate.Tree.Id), RouteTrimChoice.Describe(trim),
                    intervalSeconds.ToString("R", CultureInfo.InvariantCulture),
                    builderInterval.ToString("R", CultureInfo.InvariantCulture)));
            }

            var inputs = new RouteBuilder.RouteCreationInputs
            {
                Name = string.IsNullOrEmpty(name) ? null : name,
                DispatchIntervalSeconds = builderInterval
            };

            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, candidate.Tree, inputs, mode,
                idFactory: null,
                initialStatus: RouteStatus.Paused,
                // Belt-and-suspenders, carried over verbatim from the window path:
                // the dock-based span should never be below transit, but a degenerate
                // span must never reject an operator-initiated create.
                allowIntervalBelowTransit: true,
                trim: trimmed ? trim : null);

            if (outcome.Route == null)
            {
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "CreatePausedFromCandidate rejected tree={0} interval={1}s reason={2}",
                    RouteIds.Short(candidate.Tree.Id),
                    intervalSeconds.ToString("R", CultureInfo.InvariantCulture),
                    outcome.RejectReason ?? "<none>"));
                return new RouteCreateOutcome
                {
                    RejectReason = outcome.RejectReason,
                    IntervalSeconds = intervalSeconds
                };
            }

            string loopRefusal = trimmed ? RouteTrimService.LoopUnitRefusal(candidate.Tree, outcome.Route, trim) : null;
            if (loopRefusal != null)
            {
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "CreatePausedFromCandidate rejected tree={0} {1} reason={2} detail={3}",
                    RouteIds.Short(candidate.Tree.Id), RouteTrimChoice.Describe(trim),
                    RouteTrimRefusals.NotEligible, loopRefusal));
                return new RouteCreateOutcome
                {
                    RejectReason = RouteTrimRefusals.NotEligible,
                    TrimRefusalDetail = loopRefusal,
                    IntervalSeconds = intervalSeconds
                };
            }

            RouteStore.AddRoute(outcome.Route);
            // Mutual exclusion (design §0.6): a tree is EITHER a supply route OR a
            // manually looped recording/mission. Route looping wins.
            var clearedMissions = new List<Mission>();
            int clearedTotal = RouteTreeGuard.ForceClearManualLoopForRoute(
                outcome.Route, currentUT, clearedMissions);
            List<string> partnerCleared = RouteTreeGuard.PartnerMissionNames(outcome.Route, clearedMissions);
            int cleared = clearedTotal - partnerCleared.Count;
            RouteStaySwitch.SwitchIdle(outcome.Route, currentUT, "create");

            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "CreatePausedFromCandidate created tree={0} route={1} name='{2}' " +
                "status={3} interval={4}s transit={5}s cadence={6} manualLoopsCleared={7} " +
                "partnerMissionLoopsCleared={8}",
                RouteIds.Short(candidate.Tree.Id),
                RouteIds.Short(outcome.Route.Id),
                outcome.Route.Name ?? string.Empty,
                outcome.Route.Status,
                outcome.Route.DispatchInterval.ToString("R", CultureInfo.InvariantCulture),
                outcome.Route.RunSeconds.ToString("R", CultureInfo.InvariantCulture),
                outcome.Route.CadenceMultiplier.ToString(CultureInfo.InvariantCulture),
                cleared.ToString(CultureInfo.InvariantCulture),
                partnerCleared.Count.ToString(CultureInfo.InvariantCulture)));

            return new RouteCreateOutcome
            {
                Route = outcome.Route,
                ManualLoopsCleared = cleared,
                PartnerMissionsCleared = partnerCleared,
                IntervalSeconds = intervalSeconds
            };
        }

        /// <summary>
        /// The interval a trimmed create hands the builder: N times the trimmed span, where N
        /// is the multiplier <paramref name="intervalSeconds"/> gives on the untrimmed span
        /// exactly as the builder derives it (clamped up to the span, rounded, at least 1).
        /// </summary>
        internal static double TrimmedInterval(
            RouteAnalysisResult defaultAnalysis, RouteAnalysisResult trimmedAnalysis,
            RecordingTree tree, double intervalSeconds)
        {
            double defaultSpan = RouteAnalysisEngine.ResolveRunSpanSeconds(defaultAnalysis, tree);
            double trimmedSpan = RouteAnalysisEngine.ResolveRunSpanSeconds(trimmedAnalysis, tree);
            if (!(defaultSpan > 0.0) || !(trimmedSpan > 0.0) || !(intervalSeconds > 0.0)
                || double.IsInfinity(defaultSpan) || double.IsInfinity(trimmedSpan))
                return intervalSeconds;
            double clamped = intervalSeconds < defaultSpan ? defaultSpan : intervalSeconds;
            int n = Route.ClampCadenceMultiplier((int)System.Math.Round(clamped / defaultSpan));
            return n * trimmedSpan;
        }

        /// <summary>
        /// The default name a route created from <paramref name="candidate"/> right now
        /// gets: its source mission's name, numbered against every stored route name
        /// (committed and dormant) - see
        /// <see cref="RouteCreationFormatters.ResolveDefaultRouteName"/>. The Candidates
        /// row draws this same value, so the row shows the name Create would give.
        /// </summary>
        internal static string ResolveDefaultName(
            RouteCandidate candidate, out bool fromMission, out int existingCount)
        {
            List<string> existing = CollectStoredRouteNames();
            existingCount = existing.Count;
            return RouteCreationFormatters.ResolveDefaultRouteName(
                candidate?.Analysis, candidate?.Tree, ResolveSourceMissionName(candidate?.Tree),
                existing, out fromMission);
        }

        /// <summary>
        /// The player-facing name of the mission a candidate tree's route would repeat:
        /// the tree's ORIGINAL mission's name (clones share the tree), else the tree's own
        /// name, else null. The same chain the Logistics "Built from mission" line reads,
        /// minus its short-id fallback (an id is not a name).
        /// </summary>
        internal static string ResolveSourceMissionName(RecordingTree tree)
        {
            if (tree == null)
                return null;
            Mission mission = MissionStore.FindOriginalMission(tree.Id);
            if (!string.IsNullOrWhiteSpace(mission?.Name))
                return mission.Name;
            return string.IsNullOrWhiteSpace(tree.TreeName) ? null : tree.TreeName;
        }

        private static List<string> CollectStoredRouteNames()
        {
            var names = new List<string>();
            AddNames(RouteStore.CommittedRoutes, names);
            AddNames(RouteStore.DormantRoutes, names);
            return names;
        }

        private static void AddNames(IReadOnlyList<Route> routes, List<string> names)
        {
            if (routes == null)
                return;
            for (int i = 0; i < routes.Count; i++)
                if (!string.IsNullOrEmpty(routes[i]?.Name))
                    names.Add(routes[i].Name);
        }
    }
}
