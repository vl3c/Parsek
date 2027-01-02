using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The route side of the saved-flight hold (<see cref="SavedFlightHold"/>): a route end whose
    /// ship is held back for a saved flight is not lost. After a rewind or a Re-Fly start the
    /// ship is out of the world in every scene until the saved flight that uses it ends, so the
    /// resolver's identity steps miss, and without this question the route read as lost, or its
    /// surface-proximity step REBOUND it for good to a craft parked within the radius
    /// (<see cref="RouteEndpointTransfer.ApplyTransfers"/>, persisted; the ship that came back then
    /// lost to the neighbour's root part at the first step). Todos
    /// ROUTE-ENDPOINT-CHAIN-GHOST-PROXIMITY-REBIND and DESIGN-REVIEW-2026-12-23 X1-G1.
    ///
    /// <para>The resolver asks before both of its "not found" exits
    /// (<see cref="RouteEndpointResolver.TryResolveEndpoint"/>) and answers
    /// <see cref="FormatReason"/>: the hold token plus the UT the ship is back. The route then
    /// waits like for any temporarily missing end (a held run per crossing, no status change), and
    /// the window names the date. A ship the timeline does not bring back is not held: it is lost,
    /// and a craft within the radius may take the route over as before.</para>
    /// </summary>
    internal static class RouteEndpointChainHold
    {
        private const string Tag = "Logistics";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>The resolver reason token for a held endpoint, alone when the ship's return is
        /// already due, else followed by <c>:&lt;return UT&gt;</c> (<see cref="FormatReason"/>).
        /// Hold presentation keys on it, so it is one constant. The UT is the saved flight's end,
        /// so it does not change while the route waits and a hold episode keeps one row.</summary>
        internal const string HoldReason = "endpoint-chain-ghosted";

        /// <summary>Resolves an endpoint: false with the resolver's reason token.</summary>
        internal delegate bool EndpointProbe(RouteEndpoint endpoint, out string reason);

        /// <summary>
        /// Is the ship of <paramref name="endpoint"/> held back for a saved flight at
        /// <paramref name="currentUT"/>? It does not look for the ship: ask only after a search
        /// found none.
        /// </summary>
        internal static bool IsEndpointHeldLive(
            RouteEndpoint endpoint, double currentUT, out SavedFlightHold.Answer hold)
        {
            return SavedFlightHold.IsHeld(
                endpoint.VesselPersistentId, endpoint.LaunchGuid, endpoint.RootPartUId, currentUT,
                ReadFlightChains(), out hold);
        }

        private static IEnumerable<GhostChain> ReadFlightChains()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            return object.ReferenceEquals(flight, null) ? null : flight.ActiveGhostChains?.Values;
        }

        // Live pid -> when the ship came back at the end of a saved flight. Only runs flown late
        // read it, so the entries go with the routes' other catch-up state at every route load.
        private static readonly Dictionary<uint, double> returnedAt = new Dictionary<uint, double>();

        // The same pid -> its place in the order the ships were put back in, from 1.
        private static readonly Dictionary<uint, int> returnOrder = new Dictionary<uint, int>();

        /// <summary>How many times a ship was put back since the last route load.</summary>
        internal static int ReturnCount => returnCount;
        private static int returnCount;

        /// <summary>
        /// Parsek put the ship of <paramref name="end"/> back into the world as the vessel
        /// <paramref name="pid"/>. It is back from the end of its flight on, also when the spawn came
        /// later (a time warp defers it).
        /// </summary>
        internal static void NoteReturned(uint pid, Recording end, double nowUT)
        {
            if (pid == 0u || end == null)
                return;
            NoteReturnedAt(pid, Math.Min(nowUT, SavedFlightHold.ReturnUTOf(end)));
        }

        internal static void NoteReturnedAt(uint pid, double returnUT)
        {
            returnedAt[pid] = returnUT;
            returnOrder[pid] = ++returnCount;
        }

        internal static void ForgetReturned()
        {
            returnedAt.Clear();
            returnOrder.Clear();
            returnCount = 0;
        }

        internal static bool CameBackSince(uint pid, int seenReturns, out double returnUT)
        {
            return returnedAt.TryGetValue(pid, out returnUT) && returnOrder[pid] > seenReturns;
        }

        internal static bool AnyShipReturnedAfter(double runUT)
        {
            foreach (double returnUT in returnedAt.Values)
                if (runUT < returnUT)
                    return true;
            return false;
        }

        /// <summary>
        /// Was the ship that is the vessel <paramref name="pid"/> now still a replay at
        /// <paramref name="runUT"/>? A return ahead of <paramref name="nowUT"/> belongs to a clock
        /// that was turned back since.
        /// </summary>
        internal static bool ReturnedAfter(uint pid, double runUT, double nowUT, out double returnUT)
        {
            return returnedAt.TryGetValue(pid, out returnUT) && runUT < returnUT && returnUT <= nowUT;
        }

        /// <summary>
        /// Does <paramref name="endpoint"/> resolve for a run that docks at <paramref name="runUT"/>?
        /// The run queue flies a run after its dock (a warp, a time jump, a budget that carried it to a
        /// later frame), and the ship may have come back in between: a run is checked at its own
        /// time, so a ship that was a replay then is held for it, whenever the run is flown.
        /// </summary>
        internal static bool ResolvesAtRun(
            IRouteRuntimeEnvironment env, RouteEndpoint endpoint, double runUT, out string reason)
        {
            bool found = env.TryResolveEndpoint(endpoint, out reason);
            if (!found && !IsHold(reason))
                return false;
            return !AwayAtRun(env, endpoint, runUT, found, ref reason) && found;
        }

        /// <summary>
        /// The vessel of <paramref name="endpoint"/> for the run <paramref name="routeId"/> flies now: what
        /// every step that moves cargo asks, because only a run's first window is checked before it flies.
        /// None, with the hold's reason, when the ship was still a replay at the run's own time.
        /// </summary>
        internal static bool ResolveVesselAtRun(
            IRouteRuntimeEnvironment env, RouteEndpoint endpoint, string routeId, out Vessel vessel, out string reason)
        {
            if (!env.TryResolveEndpointVessel(endpoint, out vessel, out reason))
                return false;
            if (!AwayAtRun(env, endpoint, RouteEventLog.RunUTOr(routeId, double.NaN), true, ref reason))
                return true;
            vessel = null;
            return false;
        }

        /// <summary>The second half of <see cref="ResolvesAtRun"/>, for a caller that resolved the
        /// endpoint itself. <paramref name="reason"/> changes only when the ship was away.</summary>
        internal static bool AwayAtRun(
            IRouteRuntimeEnvironment env, RouteEndpoint endpoint, double runUT, bool found, ref string reason)
        {
            if (!(env is IRouteShipAwayProbe probe) || !probe.WasAwayAt(endpoint, runUT, found, out string away))
                return false;
            if (found)
                ParsekLog.VerboseRateLimited(Tag, "endpoint-away-at-run-" + RouteEndpointResolver.EndpointLogKey(endpoint),
                    "Endpoint was still a replay at the run's own time: pid=" + endpoint.VesselPersistentId.ToString(IC)
                    + " runUT=" + runUT.ToString("R", IC) + " reason=" + away, 5.0);
            reason = away;
            return true;
        }

        /// <summary>
        /// Is the ship of <paramref name="endpoint"/> due back before <paramref name="runUT"/>, but not put
        /// into the world yet? A time warp in flight puts ships back only when it ends, and a time
        /// jump in the frames after it. False for a run due while the ship was still away.
        /// </summary>
        internal static bool IsReturnOutstanding(
            IRouteRuntimeEnvironment env, RouteEndpoint endpoint, double runUT)
        {
            if (env.TryResolveEndpoint(endpoint, out string reason) || !IsHold(reason))
                return false;
            return !(env is IRouteShipAwayProbe probe)
                || !probe.WasAwayAt(endpoint, runUT, false, out reason)
                || !TryParseUntil(reason, out _);
        }

        /// <summary>The resolver's reason for a held endpoint. <paramref name="untilUT"/> is NaN
        /// when the return is due but has not happened yet. Pure.</summary>
        internal static string FormatReason(double untilUT)
        {
            return double.IsNaN(untilUT) ? HoldReason : HoldReason + ":" + untilUT.ToString("R", IC);
        }

        /// <summary>
        /// True when a resolver reason, or a hold detail that wraps one (<c>stop-N-...</c>,
        /// <c>origin-...</c>, an older save's <c>endpoint-destroyed-at-delivery:...</c>), is the
        /// saved-flight hold. Pure.
        /// </summary>
        internal static bool IsHold(string detail)
        {
            return detail != null && detail.IndexOf(HoldReason, StringComparison.Ordinal) >= 0;
        }

        /// <summary>The UT the held ship is back, from a detail <see cref="IsHold"/> accepts; false
        /// when it names none (the return is due, or an older build wrote it). Pure.</summary>
        internal static bool TryParseUntil(string detail, out double untilUT)
        {
            untilUT = double.NaN;
            if (!IsHold(detail)) return false;
            int at = detail.IndexOf(HoldReason, StringComparison.Ordinal) + HoldReason.Length;
            return at < detail.Length && detail[at] == ':'
                && double.TryParse(detail.Substring(at + 1), NumberStyles.Float, IC, out untilUT)
                && !double.IsNaN(untilUT) && !double.IsInfinity(untilUT);
        }

        /// <summary>
        /// The first end of <paramref name="route"/> that is held now, in the order and with the
        /// detail <see cref="RouteDispatchEvaluator.CheckEligibility"/> records it with (stops,
        /// then a vessel origin), so the window shows the wait before a crossing records it. The
        /// hold question comes before <paramref name="resolve"/>, so an end that is simply missing
        /// is never re-resolved (and never rebound) from here; a ship that is there again resolves
        /// and is not held.
        /// </summary>
        internal static bool TryGetStandingHold(
            Route route, double currentUT, EndpointProbe resolve, out string detail)
        {
            detail = null;
            if (route == null || resolve == null) return false;
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
            {
                if (route.Stops[i] == null
                    || !IsHeldNow(route.Stops[i].Endpoint, currentUT, resolve, out string stopReason)) continue;
                detail = "stop-" + i.ToString(IC) + "-" + stopReason;
                return true;
            }
            if (route.IsKscOrigin || route.IsHarvestOrigin
                || !IsHeldNow(route.Origin, currentUT, resolve, out string originReason)) return false;
            detail = "origin-" + originReason;
            return true;
        }

        private static bool IsHeldNow(
            RouteEndpoint endpoint, double currentUT, EndpointProbe resolve, out string reason)
        {
            reason = null;
            return IsEndpointHeldLive(endpoint, currentUT, out _)
                && !resolve(endpoint, out reason)
                && IsHold(reason);
        }

        /// <summary>
        /// Logs a hold (Info, rate-limited: the Logistics window re-resolves every second and the
        /// route tick too). The key carries the endpoint and the return UT, so a different hold
        /// prints at once.
        /// </summary>
        internal static void LogHold(RouteEndpoint endpoint, SavedFlightHold.Answer hold, double currentUT)
        {
            string until = double.IsNaN(hold.UntilUT) ? "due" : hold.UntilUT.ToString("R", IC);
            ParsekLog.InfoRateLimited(Tag,
                "endpoint-chain-hold-" + RouteEndpointResolver.EndpointLogKey(endpoint) + "-" + until,
                "Endpoint HELD, not lost: pid=" + endpoint.VesselPersistentId.ToString(IC)
                + " rootPartUId=" + endpoint.RootPartUId.ToString(IC)
                + " body=" + (endpoint.BodyName ?? "<none>")
                + " reason=" + HoldReason
                + " source=" + hold.Source
                + " recording=" + (hold.RecordingId ?? "<none>")
                + " untilUT=" + until
                + " ut=" + currentUT.ToString("R", IC)
                + " - a saved flight uses the ship until then and it comes back;"
                + " no nearby craft takes the route",
                30.0);
        }
    }
}
