using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;

namespace Parsek.TestCommands
{
    /// <summary>Why a <c>RouteCommand action=create</c> could not pick up a tree as a
    /// candidate. Ordered exactly like <c>RouteCandidateFinder.DeriveCandidates</c>'
    /// own gate walk so the token a lane sees names the FIRST gate that closed.</summary>
    internal enum RouteCreateRefusal
    {
        /// <summary>The tree is a candidate; create may proceed.</summary>
        None = 0,

        /// <summary>No committed tree carries that id.</summary>
        UnknownTree = 1,

        /// <summary>The operator (or a prior UI session) dismissed this candidate.</summary>
        CandidateDismissed = 2,

        /// <summary>Not every recording is <c>MergeState.Immutable</c> - run
        /// <c>SealSlot</c> first.</summary>
        TreeNotFinished = 3,

        /// <summary>The route analysis rejected the tree; the status rides along.</summary>
        CandidateIneligible = 4,

        /// <summary>Its source recording is already promoted to a stored route.</summary>
        CandidateAlreadyPromoted = 5,
    }

    /// <summary>Why a <c>RouteCommand action=link</c> could not be applied. Each member is
    /// a failure <c>RouteStore.LinkRoutes</c> distinguishes by LOG TEXT ONLY (it returns a
    /// bare false), so the classification is made BEFORE the call and the wire says
    /// which.</summary>
    internal enum RouteLinkRefusal
    {
        /// <summary>The pair may be linked (or is already the same bidirectional pair,
        /// which the store treats as an idempotent success).</summary>
        None = 0,

        /// <summary>Subject and partner are the same route.</summary>
        SelfLink = 1,

        /// <summary>Either endpoint already points at a THIRD route. The store refuses
        /// rather than re-point, so the fix is an <c>action=unlink</c> first.</summary>
        AlreadyLinkedElsewhere = 2,

        /// <summary>No <c>partner=</c> was given and
        /// <see cref="TestCommandRouteCommand.FirstUnlinkedPartner"/> found none.</summary>
        NoCandidate = 3,
    }

    /// <summary>Pure result of <see cref="TestCommandRouteCommand.ResolveRoute"/>.</summary>
    internal struct RouteSelection
    {
        internal Route Route;

        /// <summary>The REJECTED msg token, or null when exactly one route matched.</summary>
        internal string RejectReason;

        /// <summary>How many routes matched the winning tier (for the log line).</summary>
        internal int Matches;

        /// <summary>Which tier matched: <c>id</c>, <c>id-prefix</c> or <c>name</c>.</summary>
        internal string MatchKind;

        internal bool Ok => RejectReason == null && Route != null;
    }

    /// <summary>
    /// Pure decision half of the <c>RouteCommand</c> seam verb (the SIXTH strict
    /// promotion out of the M-A2 reserved list). The Unity applier
    /// (<c>ParsekTestCommandAddon.RouteCommand.cs</c>) owns the
    /// <c>RouteCreationService</c> / <c>RouteOrchestrator</c> calls; the arg grammar,
    /// the route selector and the candidate-refusal classification live here so they
    /// are xUnit-covered without KSP.
    ///
    /// <para><b>Sub-command shape.</b> One verb, an <c>action=</c> arg, exactly like
    /// <c>KscAction</c>. v1 actions are <c>create</c> (the Logistics window's "Create
    /// Route" button, driven through <c>RouteCreationService</c>) plus the three
    /// per-route operations the window's row buttons and the in-game
    /// <c>RouteRewindTimeline</c> cells drive: <c>send-once</c>, <c>pause</c>,
    /// <c>activate</c>. The round-trip and cadence lane adds three more in the same
    /// route-addressed shape: <c>link</c>, <c>unlink</c>, <c>set-cadence</c>. The
    /// endpoint lane adds <c>rescan</c>, the Logistics window's "Re-scan for endpoint"
    /// button, which exists only while the button is drawn
    /// (<see cref="RescanNotOfferedReason"/>). The <c>delete</c> action is the Logistics
    /// window's Delete button AFTER its confirm (<c>RouteStore.RemoveRoute</c>, the call the
    /// confirm's Delete callback makes); it reports whether the route had an open cycle, so
    /// a lane can delete mid-transit and read the outcome.</para>
    ///
    /// <para><b>EVERY STORE REFUSAL GETS ITS OWN TOKEN.</b> The three production methods
    /// behind the new actions (<c>RouteStore.LinkRoutes</c> / <c>UnlinkRoute</c> /
    /// <c>RouteCadence.ApplyMultiplier</c>) each fold several distinct failures into one
    /// bare <c>false</c> and distinguish them by log text: a self-link, an endpoint linked
    /// elsewhere, an already-unlinked route, an unchanged N. A lane reading one opaque
    /// <c>route-action-refused</c> could not tell a fixture problem from a spec problem, so
    /// the classification is made HERE, before the call, and the reject names the case.
    /// The <c>route-action-refused &lt;action&gt;</c> compound stays as the answer to a
    /// false the classification did not predict.</para>
    ///
    /// <para><b>CADENCE TAKES ITS OWN ARG.</b> <c>interval=</c> already means "seconds
    /// passed to the builder" on <c>action=create</c>, and a key whose unit changed with
    /// the action is how a spec author writes 3 and gets three seconds. So the multiplier
    /// is <c>cadence=</c>, matching the <c>cadence</c> key the create payload already
    /// reports.</para>
    /// </summary>
    internal static class TestCommandRouteCommand
    {
        // ---- actions ----

        internal const string ActionCreate = "create";
        internal const string ActionSendOnce = "send-once";
        internal const string ActionPause = "pause";
        internal const string ActionActivate = "activate";
        internal const string ActionLink = "link";
        internal const string ActionUnlink = "unlink";
        internal const string ActionSetCadence = "set-cadence";
        internal const string ActionRescan = "rescan";
        internal const string ActionDelete = "delete";
        internal const string ActionTrim = "trim";
        internal const string ActionSections = "sections";

        /// <summary>The route row's Go to button.</summary>
        internal const string ActionGoTo = "goto";

        /// <summary>The route row's Watch button (a second press stops the watch).</summary>
        internal const string ActionWatch = "watch";

        /// <summary>The details block's Warp to next... button: starts the warp to the route's next
        /// run, or stops the one that runs (<c>LogisticsWindowUI.TryPressRouteWarpToNext</c>).</summary>
        internal const string ActionWarpNext = "warp-next";

        /// <summary>The route row's Cancel button: takes back a Send whose run has not left
        /// (<c>RouteOrchestrator.TryCancelSendOnce</c>). The window draws the button exactly
        /// while that method accepts, so its refusal is the "not offered" answer.</summary>
        internal const string ActionCancel = "cancel";

        /// <summary>The details block's cargo rows: leave an item out or put it back
        /// (<see cref="DeliverArg"/>), and set a part's inventory spaces (<see cref="SpacesArg"/>),
        /// through the window's own click body (<c>RouteCargoConfig</c>).</summary>
        internal const string ActionCargo = "cargo";

        /// <summary>The action vocabulary, in wire spelling. Case-sensitive and
        /// exact, like every other fail-closed arg parse on this seam.</summary>
        internal static readonly string[] KnownActions =
        {
            ActionCreate, ActionSendOnce, ActionPause, ActionActivate,
            ActionLink, ActionUnlink, ActionSetCadence, ActionRescan, ActionDelete,
            ActionTrim, ActionSections, ActionGoTo, ActionWatch, ActionCancel, ActionCargo,
            ActionWarpNext
        };

        // ---- arg keys ----

        /// <summary>
        /// <c>action=link</c>'s partner route. OPEN valued and resolved through the SAME
        /// three-tier <see cref="ResolveRoute"/> as <c>route=</c>.
        ///
        /// <para>A distinct key because <c>route=</c> names the SUBJECT. ABSENT means
        /// <see cref="FirstUnlinkedPartner"/> -
        /// the <c>recording=first</c> rationale, and the only form a COMMITTED spec can
        /// write, since a route id is a fresh Guid minted at create time.</para>
        /// </summary>
        internal const string PartnerArg = "partner";

        /// <summary><c>action=set-cadence</c>'s REQUIRED multiplier N (the number of
        /// transit spans between dispatches). Deliberately NOT <c>interval=</c>, which
        /// already means seconds on <c>action=create</c>.</summary>
        internal const string CadenceArg = "cadence";

        /// <summary><c>action=cargo</c>'s required item: a resource name or a KSP part name.</summary>
        internal const string ItemArg = "item";

        /// <summary><c>action=cargo</c>'s optional stop index, from 0 as the route log lines print
        /// it; absent = the first stop that records a delivery of the item.</summary>
        internal const string StopArg = "stop";

        /// <summary><c>action=cargo</c>: <c>true</c> delivers the item, <c>false</c> leaves it out.</summary>
        internal const string DeliverArg = "deliver";

        /// <summary><c>action=cargo</c>: the part's number of inventory spaces, 1 to 99.</summary>
        internal const string SpacesArg = "spaces";

        // ---- reject tokens ----

        /// <summary><c>action=</c> absent. Shares <c>KscAction</c>'s token.</summary>
        internal const string MissingArgReason = "missing-arg";

        /// <summary><c>action=</c> present but not one of <see cref="KnownActions"/>.
        /// Shares <c>KscAction</c>'s token.</summary>
        internal const string UnknownActionReason = "unknown-action";

        /// <summary><c>create</c> without <c>tree=</c>. Shares the loop lanes' token.</summary>
        internal const string TreeArgMissingReason = "tree-arg-missing";

        /// <summary>An operation action without <c>route=</c>.</summary>
        internal const string RouteArgMissingReason = "route-arg-missing";

        /// <summary>No stored route matched the selector.</summary>
        internal const string UnknownRouteReason = "unknown-route";

        /// <summary>More than one stored route matched the selector.</summary>
        internal const string RouteAmbiguousReason = "route-ambiguous";

        /// <summary><c>interval=</c> present and not a finite positive
        /// InvariantCulture double. Shares <c>MissionConfig</c>'s token.</summary>
        internal const string IntervalArgInvalidReason = "interval-arg-invalid";

        /// <summary>The flight is not committed yet, or a Re-Fly of it is running.</summary>
        internal const string TreeNotFinishedReason = "tree-not-finished";

        /// <summary>Route analysis rejected the tree; the <c>RouteAnalysisStatus</c>
        /// rides as the compound tail.</summary>
        internal const string CandidateIneligibleReason = "candidate-ineligible";

        /// <summary>The source recording is already promoted to a stored route.</summary>
        internal const string CandidateAlreadyPromotedReason = "candidate-already-promoted";

        /// <summary>The candidate was dismissed in the Logistics window.</summary>
        internal const string CandidateDismissedReason = "candidate-dismissed";

        /// <summary>The builder declined; its own reason rides as the compound tail.</summary>
        internal const string RouteBuildRejectedReason = "route-build-rejected";

        /// <summary>The orchestrator declined the operation (wrong status for the
        /// action); the action rides as the compound tail and the observed status goes
        /// in the payload.</summary>
        internal const string RouteActionRefusedReason = "route-action-refused";

        /// <summary><c>goto</c> / <c>watch</c> with the Logistics window closed: the row and
        /// its buttons are not on the screen.</summary>
        internal const string LogisticsWindowClosedReason = "logistics-window-closed";

        /// <summary><c>goto</c> / <c>watch</c> on a button the window draws greyed; the greyed
        /// reason rides in the log line and the message tail.</summary>
        internal const string PressGreyedReason = "press-greyed";

        // ---- arg parsing ----

        /// <summary>Fail-closed, case-sensitive action parse (the <c>scene=</c> /
        /// <c>site=</c> convention). Pure.</summary>
        internal static bool IsKnownAction(string action)
        {
            if (string.IsNullOrEmpty(action))
                return false;
            for (int i = 0; i < KnownActions.Length; i++)
                if (string.Equals(KnownActions[i], action, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>True when the action addresses an EXISTING route (needs
        /// <c>route=</c>) rather than creating one. Pure.</summary>
        internal static bool IsRouteOperation(string action)
        {
            return IsStatusOperation(action)
                || string.Equals(action, ActionLink, StringComparison.Ordinal)
                || string.Equals(action, ActionUnlink, StringComparison.Ordinal)
                || string.Equals(action, ActionSetCadence, StringComparison.Ordinal)
                || string.Equals(action, ActionRescan, StringComparison.Ordinal)
                || string.Equals(action, ActionDelete, StringComparison.Ordinal)
                || string.Equals(action, ActionTrim, StringComparison.Ordinal)
                || string.Equals(action, ActionSections, StringComparison.Ordinal)
                || string.Equals(action, ActionGoTo, StringComparison.Ordinal)
                || string.Equals(action, ActionWatch, StringComparison.Ordinal)
                || string.Equals(action, ActionWarpNext, StringComparison.Ordinal)
                || string.Equals(action, ActionCargo, StringComparison.Ordinal);
        }

        /// <summary>True for the four actions that hand the route to
        /// <c>RouteOrchestrator</c> and report only its status. The rest of
        /// <see cref="IsRouteOperation"/> still addresses an existing route but calls a
        /// different production surface and reports different before/after fields. Pure.
        /// </summary>
        internal static bool IsStatusOperation(string action)
        {
            return string.Equals(action, ActionSendOnce, StringComparison.Ordinal)
                || string.Equals(action, ActionPause, StringComparison.Ordinal)
                || string.Equals(action, ActionActivate, StringComparison.Ordinal)
                || string.Equals(action, ActionCancel, StringComparison.Ordinal);
        }

        /// <summary>
        /// Parses <c>action=set-cadence</c>'s REQUIRED <see cref="CadenceArg"/>: an
        /// InvariantCulture integer of at least 1. Missing and invalid are DISTINCT
        /// rejects, and a sub-1 value is INVALID rather than clamped - see
        /// <see cref="CadenceArgInvalidReason"/>. Pure.
        /// </summary>
        internal static bool TryParseCadenceArg(string raw, out int multiplier,
                                                out string rejectReason)
        {
            multiplier = 0;
            if (string.IsNullOrEmpty(raw))
            {
                rejectReason = CadenceArgMissingReason;
                return false;
            }
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture,
                              out multiplier)
                || multiplier < 1)
            {
                rejectReason = CadenceArgInvalidReason;
                return false;
            }
            rejectReason = null;
            return true;
        }

        /// <summary>The parsed arguments of <c>action=cargo</c>, checked against the route.</summary>
        internal struct RouteCargoArgs
        {
            public string Item;
            public bool IsPart;
            public int StopIndex;
            /// <summary>Null when not given.</summary>
            public bool? Deliver;
            /// <summary>0 when not given.</summary>
            public int Spaces;
        }

        /// <summary>
        /// Parses <c>action=cargo</c>: <see cref="ItemArg"/>, at least one of
        /// <see cref="DeliverArg"/> and <see cref="SpacesArg"/> (a stored part only), and the
        /// optional <see cref="StopArg"/>. An item the stop does not deliver is
        /// <see cref="CargoItemUnknownReason"/>. Pure.
        /// </summary>
        internal static bool TryParseCargoArgs(
            Route route, string item, string stopRaw, string deliverRaw, string spacesRaw,
            out RouteCargoArgs args, out string rejectReason)
        {
            args = new RouteCargoArgs { Item = item, StopIndex = -1 };
            rejectReason = CargoArgInvalidReason;
            bool hasDeliver = !string.IsNullOrEmpty(deliverRaw), hasSpaces = !string.IsNullOrEmpty(spacesRaw);
            if (string.IsNullOrEmpty(item) || !hasDeliver && !hasSpaces)
                return false;
            if (hasDeliver)
            {
                if (deliverRaw != "true" && deliverRaw != "false")
                    return false;
                args.Deliver = deliverRaw == "true";
            }
            if (hasSpaces && (!int.TryParse(spacesRaw, NumberStyles.None, CultureInfo.InvariantCulture, out args.Spaces)
                || RouteCargoSettings.ClampSpaces(args.Spaces) != args.Spaces))
                return false;
            int stop = -1;
            if (!string.IsNullOrEmpty(stopRaw)
                && !int.TryParse(stopRaw, NumberStyles.None, CultureInfo.InvariantCulture, out stop))
                return false;

            int count = route?.Stops?.Count ?? 0;
            for (int i = stop < 0 ? 0 : stop; i < (stop < 0 ? count : stop + 1); i++)
            {
                bool resource = RouteCargoConfig.HasItem(route, i, item, isPart: false);
                if (!resource && !RouteCargoConfig.HasItem(route, i, item, isPart: true))
                    continue;
                args.StopIndex = i;
                args.IsPart = !resource;
                rejectReason = hasSpaces && resource ? CargoArgInvalidReason : null;
                return rejectReason == null;
            }
            rejectReason = CargoItemUnknownReason;
            return false;
        }

        /// <summary>
        /// Maps a <see cref="ResolveRoute"/> reject on the PARTNER selector onto the
        /// partner-scoped token, so one message cannot leave a lane guessing which of the
        /// two selectors missed. Pure.
        /// </summary>
        internal static string MapPartnerReject(string routeReject)
        {
            if (string.Equals(routeReject, RouteAmbiguousReason, StringComparison.Ordinal))
                return PartnerAmbiguousReason;
            return UnknownPartnerReason;
        }

        /// <summary>
        /// The partner an <c>action=link</c> without <c>partner=</c> takes: the first route
        /// other than <paramref name="sourceId"/>, in input order, that has an id and is not
        /// linked (a route has at most one partner). Null when there is none. Pure.
        /// </summary>
        internal static Route FirstUnlinkedPartner(IReadOnlyList<Route> routes, string sourceId)
        {
            if (routes == null || string.IsNullOrEmpty(sourceId))
                return null;
            for (int i = 0; i < routes.Count; i++)
            {
                Route r = routes[i];
                if (r != null && !string.IsNullOrEmpty(r.Id) && string.IsNullOrEmpty(r.LinkedRouteId)
                    && !string.Equals(r.Id, sourceId, StringComparison.Ordinal))
                    return r;
            }
            return null;
        }

        /// <summary>
        /// Classifies an <c>action=link</c> pair BEFORE <c>RouteStore.LinkRoutes</c> is
        /// called, in that method's own guard order (self, then either endpoint linked
        /// elsewhere).
        ///
        /// <para>An already-bidirectional SAME pair is <see cref="RouteLinkRefusal.None"/>,
        /// not a refusal: the store accepts it as an idempotent true that deliberately
        /// preserves the live alternation cursors, and a lane re-asserting a link must see
        /// that success rather than a complaint.</para>
        /// Pure.
        /// </summary>
        internal static RouteLinkRefusal ClassifyLink(string subjectId, string subjectPartnerId,
                                                      string partnerId, string partnerPartnerId)
        {
            if (string.IsNullOrEmpty(partnerId))
                return RouteLinkRefusal.NoCandidate;
            if (string.Equals(subjectId, partnerId, StringComparison.Ordinal))
                return RouteLinkRefusal.SelfLink;

            bool subjectElsewhere = !string.IsNullOrEmpty(subjectPartnerId)
                && !string.Equals(subjectPartnerId, partnerId, StringComparison.Ordinal);
            bool partnerElsewhere = !string.IsNullOrEmpty(partnerPartnerId)
                && !string.Equals(partnerPartnerId, subjectId, StringComparison.Ordinal);
            if (subjectElsewhere || partnerElsewhere)
                return RouteLinkRefusal.AlreadyLinkedElsewhere;

            return RouteLinkRefusal.None;
        }

        /// <summary>The wire msg token for a link refusal. Pure.</summary>
        internal static string LinkRefusalToken(RouteLinkRefusal refusal)
        {
            switch (refusal)
            {
                case RouteLinkRefusal.SelfLink: return LinkSelfReason;
                case RouteLinkRefusal.AlreadyLinkedElsewhere: return LinkAlreadyLinkedReason;
                case RouteLinkRefusal.NoCandidate: return LinkNoCandidateReason;
                default: return null;
            }
        }

        /// <summary>
        /// Optional positive interval. Null/empty parses to 0.0, the "use the route's
        /// snapped minimum" sentinel (<c>MissionConfig.TryParseIntervalArg</c>'s exact
        /// shape); a present value must be a finite positive InvariantCulture double.
        /// Pure.
        /// </summary>
        internal static bool TryParseIntervalArg(string raw, out double seconds)
        {
            seconds = 0.0;
            if (string.IsNullOrEmpty(raw))
                return true;
            if (!double.TryParse(raw, NumberStyles.Float,
                                 CultureInfo.InvariantCulture, out seconds))
                return false;
            return !double.IsNaN(seconds) && !double.IsInfinity(seconds) && seconds > 0.0;
        }

        /// <summary>Optional route name: null/empty means "let the builder name it".
        /// Pure.</summary>
        internal static string ResolveName(string raw)
        {
            return string.IsNullOrEmpty(raw) ? null : raw;
        }

        // ---- route selector ----

        /// <summary>
        /// Resolve a stored route from a caller-supplied selector, in three tiers:
        /// (1) exact <c>Id</c>, (2) unique <c>Id</c> PREFIX, (3) unique exact
        /// <c>Name</c>. A tier that matches more than once is
        /// <see cref="RouteAmbiguousReason"/> rather than an arbitrary pick; nothing
        /// matched at all is <see cref="UnknownRouteReason"/>.
        ///
        /// <para><b>Why a prefix tier exists.</b> A route id is a bare
        /// <c>Guid.NewGuid().ToString("N")</c> minted at create time, so a spec cannot
        /// pin one; what a lane HAS is the 8-char short id every log line prints
        /// (<c>RouteIds.Short</c>) or the create step's own OK payload. The prefix tier
        /// makes the logged handle directly usable. Prefix matching is
        /// ordinal-ignore-case because the ids are hex.</para>
        ///
        /// <para>The exact-id tier runs FIRST and alone: an id that IS a route wins
        /// even if it also prefixes another, which is the only way an exact handle can
        /// never be made ambiguous by an unrelated route appearing later.</para>
        /// Pure.
        /// </summary>
        internal static RouteSelection ResolveRoute(IReadOnlyList<Route> routes, string selector)
        {
            if (string.IsNullOrEmpty(selector))
                return new RouteSelection { RejectReason = RouteArgMissingReason };
            if (routes == null || routes.Count == 0)
                return new RouteSelection { RejectReason = UnknownRouteReason };

            for (int i = 0; i < routes.Count; i++)
            {
                Route r = routes[i];
                if (r != null && string.Equals(r.Id, selector, StringComparison.Ordinal))
                    return new RouteSelection { Route = r, Matches = 1, MatchKind = "id" };
            }

            RouteSelection byPrefix = SingleMatch(
                routes, selector, "id-prefix",
                (r, s) => !string.IsNullOrEmpty(r.Id)
                          && r.Id.StartsWith(s, StringComparison.OrdinalIgnoreCase));
            if (byPrefix.Ok || byPrefix.RejectReason == RouteAmbiguousReason)
                return byPrefix;

            RouteSelection byName = SingleMatch(
                routes, selector, "name",
                (r, s) => string.Equals(r.Name, s, StringComparison.Ordinal));
            if (byName.Ok || byName.RejectReason == RouteAmbiguousReason)
                return byName;

            return new RouteSelection { RejectReason = UnknownRouteReason };
        }

        private static RouteSelection SingleMatch(
            IReadOnlyList<Route> routes, string selector, string kind,
            Func<Route, string, bool> predicate)
        {
            Route hit = null;
            int matches = 0;
            for (int i = 0; i < routes.Count; i++)
            {
                Route r = routes[i];
                if (r == null || !predicate(r, selector))
                    continue;
                matches++;
                if (hit == null)
                    hit = r;
            }
            if (matches == 1)
                return new RouteSelection { Route = hit, Matches = 1, MatchKind = kind };
            if (matches > 1)
                return new RouteSelection
                {
                    RejectReason = RouteAmbiguousReason,
                    Matches = matches,
                    MatchKind = kind
                };
            return new RouteSelection { RejectReason = UnknownRouteReason, Matches = 0 };
        }

        // ---- create refusal classification ----

        /// <summary>
        /// Which candidacy gate closed, walked in
        /// <c>RouteCandidateFinder.DeriveCandidates</c>' own order (dismissed, finished,
        /// eligible, already-promoted) so the token names the FIRST closed gate and a
        /// lane's fix is the right one. Pure.
        /// </summary>
        internal static RouteCreateRefusal ClassifyCreateRefusal(
            bool treeFound,
            bool dismissed,
            bool treeFinished,
            bool analysisEligible,
            bool alreadyPromoted)
        {
            if (!treeFound) return RouteCreateRefusal.UnknownTree;
            if (dismissed) return RouteCreateRefusal.CandidateDismissed;
            if (!treeFinished) return RouteCreateRefusal.TreeNotFinished;
            if (!analysisEligible) return RouteCreateRefusal.CandidateIneligible;
            if (alreadyPromoted) return RouteCreateRefusal.CandidateAlreadyPromoted;
            return RouteCreateRefusal.None;
        }

        /// <summary>The wire msg token for a refusal. Pure.</summary>
        internal static string RefusalToken(RouteCreateRefusal refusal)
        {
            switch (refusal)
            {
                case RouteCreateRefusal.UnknownTree: return TestCommandSealSlot.UnknownTreeReason;
                case RouteCreateRefusal.CandidateDismissed: return CandidateDismissedReason;
                case RouteCreateRefusal.TreeNotFinished: return TreeNotFinishedReason;
                case RouteCreateRefusal.CandidateIneligible: return CandidateIneligibleReason;
                case RouteCreateRefusal.CandidateAlreadyPromoted: return CandidateAlreadyPromotedReason;
                default: return null;
            }
        }

        /// <summary>
        /// The full refusal msg, carrying the analysis status as a compound tail on the
        /// ineligible branch (<c>candidate-ineligible MissingRouteProof</c>; the wire
        /// percent-encodes the space and the harness classifies off the head token, the
        /// <c>refly-gate</c> shape). Pure.
        /// </summary>
        internal static string RefusalMsg(RouteCreateRefusal refusal, RouteAnalysisStatus status)
        {
            string token = RefusalToken(refusal);
            if (token == null)
                return null;
            return refusal == RouteCreateRefusal.CandidateIneligible
                ? token + " " + status
                : token;
        }

        /// <summary>Compound msg for a builder decline. Pure.</summary>
        internal static string BuildRejectedMsg(string builderReason)
        {
            return RouteBuildRejectedReason + " "
                   + (string.IsNullOrEmpty(builderReason) ? "unknown" : builderReason);
        }

        /// <summary><c>action=link</c> named a <c>partner=</c> no stored route matched.
        /// Distinct from <see cref="UnknownRouteReason"/> so a lane knows WHICH of the two
        /// selectors missed.</summary>
        internal const string UnknownPartnerReason = "unknown-partner";

        /// <summary><c>partner=</c> matched more than one stored route.</summary>
        internal const string PartnerAmbiguousReason = "partner-ambiguous";

        /// <summary><c>partner=</c> named the subject itself. The store refuses and logs;
        /// this names it on the wire.</summary>
        internal const string LinkSelfReason = "link-self";

        /// <summary>Subject or partner already points at a THIRD route. The remedy is
        /// <c>action=unlink</c> first, which is why this is not folded into the generic
        /// refusal.</summary>
        internal const string LinkAlreadyLinkedReason = "link-already-linked";

        /// <summary>No <c>partner=</c> and no free partner: every
        /// other stored route is already linked, or there is no other route.</summary>
        internal const string LinkNoCandidateReason = "link-no-candidate";

        /// <summary><c>action=unlink</c> on a route that carries no
        /// <c>LinkedRouteId</c>. <c>UnlinkRoute</c> returns FALSE for this, which must not
        /// read as an error: nothing was wrong, there was simply nothing to
        /// break.</summary>
        internal const string RouteNotLinkedReason = "route-not-linked";

        /// <summary><c>action=set-cadence</c> without <c>cadence=</c>.</summary>
        internal const string CadenceArgMissingReason = "cadence-arg-missing";

        /// <summary><c>cadence=</c> present and not an InvariantCulture integer of at least
        /// 1. REJECTED rather than clamped: <c>ApplyMultiplier</c> clamps N &gt;= 1
        /// silently, so a spec that wrote 0 would read as a successful edit to 1.</summary>
        internal const string CadenceArgInvalidReason = "cadence-arg-invalid";

        /// <summary><c>cadence=</c> equals the route's current multiplier.
        /// <c>ApplyMultiplier</c> no-ops false on this, which is not a failure - the route
        /// is already where the lane asked for.</summary>
        internal const string CadenceUnchangedReason = "cadence-unchanged";

        /// <summary><c>action=rescan</c> on a route whose Logistics row draws no enabled
        /// "Re-scan for endpoint" button (<c>LogisticsEndpointRescan.IsOffered</c>: the
        /// route is not EndpointLost, or no stop is a surface endpoint with a body). The
        /// player cannot press it there, so neither can the seam.</summary>
        internal const string RescanNotOfferedReason = "rescan-not-offered";

        /// <summary><c>action=cargo</c>: no <c>item=</c>, neither <c>deliver=</c> nor
        /// <c>spaces=</c>, a value that does not parse, or <c>spaces=</c> on a resource.</summary>
        internal const string CargoArgInvalidReason = "cargo-arg-invalid";

        /// <summary><c>action=cargo</c>: the stop (or no stop) records a delivery of the item, so
        /// the window draws no row for it.</summary>
        internal const string CargoItemUnknownReason = "cargo-item-unknown";

        /// <summary><c>action=cargo</c>: the item already has every value asked for.</summary>
        internal const string CargoUnchangedReason = "cargo-unchanged";

        // ---- trim (plan-route-loop-start-choice.md 2.8) ----

        /// <summary><c>action=trim</c>'s required and <c>action=create</c>'s optional start:
        /// <c>default</c>, <c>stop:&lt;n&gt;</c> or <c>mining</c>.</summary>
        internal const string StartArg = "start";

        /// <summary>The optional end: <c>&lt;n&gt;</c>, absent = the last stop.</summary>
        internal const string EndArg = "end";

        internal const string StartDefaultValue = "default";
        internal const string StartMiningValue = "mining";
        internal const string StartStopPrefix = "stop:";

        /// <summary>A <c>start=</c> / <c>end=</c> that does not parse, a missing
        /// <c>start=</c> on <c>action=trim</c>, or a number outside the cargo windows.</summary>
        internal const string TrimArgInvalidReason = RouteTrimRefusals.ArgInvalid;

        /// <summary>The parsed <c>start=</c> / <c>end=</c> pair. Numbers are 1-based among the
        /// Default run's cargo windows in dock order; 0 = not given.</summary>
        internal struct RouteTrimArgs
        {
            public bool HasStart;
            public RouteStartKind StartKind;
            public int StartNumber;
            public int EndNumber;
            public bool Any => HasStart || EndNumber > 0;
        }

        /// <summary>
        /// Parses <c>start=</c> and <c>end=</c>. Case-sensitive, InvariantCulture integers of
        /// at least 1. <paramref name="startRequired"/> (<c>action=trim</c>) refuses a
        /// missing start; on <c>action=create</c> an end alone keeps the Default start. Pure.
        /// </summary>
        internal static bool TryParseTrimArgs(string startRaw, string endRaw, bool startRequired, out RouteTrimArgs args)
        {
            args = default(RouteTrimArgs);
            if (string.IsNullOrEmpty(startRaw))
            {
                if (startRequired)
                    return false;
            }
            else if (string.Equals(startRaw, StartDefaultValue, StringComparison.Ordinal))
            {
                args.HasStart = true;
                args.StartKind = RouteStartKind.Default;
            }
            else if (string.Equals(startRaw, StartMiningValue, StringComparison.Ordinal))
            {
                args.HasStart = true;
                args.StartKind = RouteStartKind.Harvest;
            }
            else if (startRaw.StartsWith(StartStopPrefix, StringComparison.Ordinal)
                && TryParseWindowNumber(startRaw.Substring(StartStopPrefix.Length), out int n))
            {
                args.HasStart = true;
                args.StartKind = RouteStartKind.Stop;
                args.StartNumber = n;
            }
            else
            {
                return false;
            }
            if (!string.IsNullOrEmpty(endRaw))
            {
                if (!TryParseWindowNumber(endRaw, out int end))
                    return false;
                args.EndNumber = end;
            }
            return true;
        }

        private static bool TryParseWindowNumber(string raw, out int n)
        {
            n = 0;
            if (string.IsNullOrEmpty(raw))
                return false;
            for (int i = 0; i < raw.Length; i++)
                if (raw[i] < '0' || raw[i] > '9')
                    return false;
            return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n >= 1;
        }

        /// <summary>
        /// Turns parsed args into a <see cref="RouteTrimChoice"/> over the Default run's cargo
        /// windows. False when a number is past the last window. An end at the last window
        /// is no end (the untrimmed end). Pure.
        /// </summary>
        internal static bool TryResolveTrimChoice(RouteTrimArgs args, IList<string> cargoWindowIds, out RouteTrimChoice choice)
        {
            choice = null;
            int count = cargoWindowIds != null ? cargoWindowIds.Count : 0;
            if (args.StartNumber > count || args.EndNumber > count)
                return false;
            var start = new RouteStartChoice { Kind = args.HasStart ? args.StartKind : RouteStartKind.Default };
            if (start.Kind == RouteStartKind.Stop)
                start.WindowId = cargoWindowIds[args.StartNumber - 1];
            string end = args.EndNumber > 0 && args.EndNumber < count ? cargoWindowIds[args.EndNumber - 1] : null;
            choice = new RouteTrimChoice { Start = start, EndWindowId = end };
            return true;
        }

        /// <summary>The wire form of a choice's start: <c>default</c>, <c>stop:&lt;n&gt;</c>, <c>mining</c>. Pure.</summary>
        internal static string FormatStartArg(RouteTrimChoice choice, IList<string> cargoWindowIds)
        {
            switch (RouteTrimChoice.StartKindOf(choice))
            {
                case RouteStartKind.Stop:
                    return StartStopPrefix + WindowNumber(cargoWindowIds, choice.Start.WindowId).ToString(CultureInfo.InvariantCulture);
                case RouteStartKind.Harvest:
                    return StartMiningValue;
                default:
                    return StartDefaultValue;
            }
        }

        /// <summary>The 1-based number of the stop a choice ends at (the last window when it
        /// carries no end). Pure.</summary>
        internal static int EndNumberOf(RouteTrimChoice choice, IList<string> cargoWindowIds)
        {
            int count = cargoWindowIds != null ? cargoWindowIds.Count : 0;
            return string.IsNullOrEmpty(choice?.EndWindowId) ? count : WindowNumber(cargoWindowIds, choice.EndWindowId);
        }

        private static int WindowNumber(IList<string> cargoWindowIds, string windowId)
        {
            for (int i = 0; cargoWindowIds != null && i < cargoWindowIds.Count; i++)
                if (string.Equals(cargoWindowIds[i], windowId, StringComparison.Ordinal))
                    return i + 1;
            return 0;
        }

        /// <summary>The msg of a refused trim: the token, then the analysis or builder
        /// detail for <c>trim-not-eligible</c>. Pure.</summary>
        internal static string TrimRefusedMsg(string token, string detail)
        {
            string head = string.IsNullOrEmpty(token) ? RouteTrimRefusals.NotEligible : token;
            return string.IsNullOrEmpty(detail) ? head : head + " " + detail;
        }

        /// <summary>The <c>action=sections</c> payload body: <c>section&lt;i&gt;</c> = kind, then
        /// <c>window</c> (cargo window number, <c>-</c> for none), <c>startUT</c>,
        /// <c>canStart</c>, <c>canEnd</c> and <c>ticked</c> per row. Pure.</summary>
        internal static List<KeyValuePair<string, string>> BuildSectionsPayloadBody(List<RouteTrimSection> rows)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var body = new List<KeyValuePair<string, string>>();
            for (int i = 0; rows != null && i < rows.Count; i++)
            {
                RouteTrimSection row = rows[i];
                string prefix = "section" + i.ToString(ic);
                body.Add(new KeyValuePair<string, string>(prefix, row.Kind.ToString()));
                body.Add(new KeyValuePair<string, string>(prefix + "window",
                    row.CargoWindowNumber > 0 ? row.CargoWindowNumber.ToString(ic) : "-"));
                body.Add(new KeyValuePair<string, string>(prefix + "startUT", row.StartUT.ToString("R", ic)));
                body.Add(new KeyValuePair<string, string>(prefix + "canStart", row.CanStartHere ? "true" : "false"));
                body.Add(new KeyValuePair<string, string>(prefix + "canEnd", row.CanEndHere ? "true" : "false"));
                body.Add(new KeyValuePair<string, string>(prefix + "ticked", row.Ticked ? "true" : "false"));
            }
            return body;
        }

        /// <summary>Compound msg for an orchestrator decline. Pure.</summary>
        internal static string ActionRefusedMsg(string action)
        {
            return RouteActionRefusedReason + " "
                   + (string.IsNullOrEmpty(action) ? "unknown" : action);
        }
    }
}
