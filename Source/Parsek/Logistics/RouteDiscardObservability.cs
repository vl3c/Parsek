using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.Logistics
{
    /// <summary>
    /// Rec-3 (the non-rewind discard leak) — discard-time OBSERVABILITY reporter.
    /// Plan <c>docs/dev/plans/fix-logistics-rewind-determinism.md</c> Phase 4;
    /// report <c>docs/dev/research/logistics-time-rewind-compat-report.md</c> risk #6.
    ///
    /// <para><b>The leak this makes visible (it does NOT fix it).</b> A recurring
    /// supply route fires LIVE on a UT-pinned loop grid and physically mutates the
    /// world through three writers with NO reverse method
    /// (<c>LiveDeliveryWriters</c>, <c>LiveOriginDebitWriters</c>,
    /// <c>LiveInventoryPickupWriter</c>). Their only rollback is the
    /// Rewind-to-Separation full-world quicksave. When a route physically fires
    /// INSIDE a segment the player then discards WITHOUT a rewind, that mutation
    /// persists in the surviving timeline with no rollback path. Route events move no
    /// funds (todo LOGISTICS-WITHOUT-MONEY) and live in the route event log, which the
    /// recording-scoped discard purge never touches, so the cargo persists consistently; it is
    /// a discard-INTENT residual, not a free/lost-resources desync — but it is
    /// invisible in the log.</para>
    ///
    /// <para><b>What this does.</b> At each non-rewind discard core it computes the
    /// discarded segment's UT window and emits ONE <c>Info</c> summarizing the
    /// physical route mutations that fired inside it and stay, so they are greppable
    /// (<c>[Route] ... Rec-3 residual</c>). Never a <c>Warn</c>: routes run on their own
    /// while the player flies, and keeping what they moved is the ratified rule (logistics
    /// design 10, option C). It changes NO behavior: nothing is reversed, retired, or
    /// gated.</para>
    ///
    /// <para><b>Rewind/RP-backed discards are skipped.</b> A discard whose session has
    /// a reachable full-world quicksave (a Re-Fly / RewindPoint-backed session) is
    /// classified revertable by <see cref="RouteRevertSafety.PhysicalMutationRevertable"/>
    /// and reports nothing — the quicksave restore is its rollback path.</para>
    ///
    /// <para><b>ERS/ELS grep-gate:</b> every method takes the route events + the
    /// discarded recordings BY PARAMETER (the discard core passes the route event log
    /// in), so this file reads neither the static ledger nor the committed-recordings
    /// store and needs no allowlist entry.</para>
    /// </summary>
    internal static class RouteDiscardObservability
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Computes the inclusive UT window <c>[<paramref name="minUT"/>,
        /// <paramref name="maxUT"/>]</c> spanned by the discarded recordings, from each
        /// recording's <see cref="Recording.StartUT"/> / <see cref="Recording.EndUT"/>.
        /// Recordings with no real bounds (both ends at the literal <c>0.0</c> fallback,
        /// or a NaN end) are skipped so a boundsless placeholder cannot drag the window
        /// down to zero and over-report. Returns false when no recording contributes a
        /// usable span (then the caller reports nothing).
        /// </summary>
        internal static bool TryComputeDiscardedWindow(
            IEnumerable<Recording> recordings, out double minUT, out double maxUT)
        {
            minUT = double.PositiveInfinity;
            maxUT = double.NegativeInfinity;
            bool any = false;

            if (recordings != null)
            {
                foreach (Recording rec in recordings)
                {
                    if (rec == null)
                        continue;

                    double s = rec.StartUT;
                    double e = rec.EndUT;

                    // Skip the boundsless-placeholder signature (no trajectory and no
                    // explicit bounds => both fall back to 0.0), any non-finite bound, and
                    // an INVERTED span (e < s). Inversion happens for a start-only recording
                    // (ExplicitStartUT set, ExplicitEndUT NaN => StartUT > 0 but EndUT falls
                    // back to 0.0); accepting it would push maxUT below minUT and make the
                    // whole window select nothing (silent under-report).
                    if (double.IsNaN(s) || double.IsNaN(e) || double.IsInfinity(s) || double.IsInfinity(e))
                        continue;
                    if (s == 0.0 && e == 0.0)
                        continue;
                    if (e < s)
                        continue;

                    if (s < minUT) minUT = s;
                    if (e > maxUT) maxUT = e;
                    any = true;
                }
            }

            if (!any)
            {
                minUT = 0.0;
                maxUT = 0.0;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Pure: the recordings a tree teardown really discards, those
        /// <paramref name="isCommitted"/> does not name. A committed one survives the teardown
        /// with the span it was flown in, which is not the discarded flight's.
        /// </summary>
        internal static List<Recording> SelectDiscarded(
            IEnumerable<Recording> recordings, Func<string, bool> isCommitted)
        {
            var discarded = new List<Recording>();
            foreach (Recording rec in recordings)
            {
                if (rec != null && !isCommitted(rec.RecordingId))
                    discarded.Add(rec);
            }
            return discarded;
        }

        /// <summary>
        /// Pure decision + summary: counts the physical route mutations
        /// (<see cref="RouteEventRetire.IsPhysicalRouteMutation"/>) among the
        /// route events inside <c>[<paramref name="minUT"/>,
        /// <paramref name="maxUT"/>]</c> that a non-rewind discard leaves un-reversed,
        /// and builds a human-readable <paramref name="summary"/>. Returns 0 (and an
        /// empty summary) when the discard is rewind/RP-backed (the quicksave is its
        /// rollback) or when no physical route event fired in the window. No side effects.
        /// </summary>
        internal static int SummarizePhysicalLeak(
            IReadOnlyList<RouteEvent> events,
            double minUT,
            double maxUT,
            bool rewindOrRpBacked,
            out string summary)
        {
            summary = string.Empty;

            // At discard time the segment is definitionally a non-rewind in-flight
            // segment (inFlightNonRewindSegment: true), so the classifier reduces to
            // "revertable IFF rewind/RP-backed". A revertable discard leaks nothing.
            if (RouteRevertSafety.PhysicalMutationRevertable(
                    rewindOrRpBacked, inFlightNonRewindSegment: true))
                return 0;

            List<RouteEvent> inWindow =
                RouteEventRetire.SelectInWindow(events, minUT, maxUT);
            if (inWindow.Count == 0)
                return 0;

            var sb = new StringBuilder();
            int leaked = 0;
            for (int i = 0; i < inWindow.Count; i++)
            {
                RouteEvent a = inWindow[i];
                if (!RouteEventRetire.IsPhysicalRouteMutation(a))
                    continue;

                leaked++;
                if (sb.Length > 0)
                    sb.Append("; ");
                sb.Append("route '").Append(a.RouteId ?? "<?>").Append("'");
                if (!string.IsNullOrEmpty(a.RouteCycleId))
                    sb.Append("/cycle ").Append(a.RouteCycleId);
                sb.Append(' ').Append(a.Type).Append(' ').Append(DescribeManifest(a));
            }

            if (leaked == 0)
                return 0;

            summary = leaked + " route physical mutation(s) fired while the discarded flight was flown ["
                + minUT.ToString("F1", IC) + ".." + maxUT.ToString("F1", IC)
                + "] and stay: a discard without a rewind takes back nothing a route moved: " + sb;
            return leaked;
        }

        /// <summary>
        /// The discard-core entry point: computes the discarded window from
        /// <paramref name="discardedRecordings"/>, summarizes the physical route leak,
        /// and emits ONE <c>Info</c> when there is one. Returns the leaked-event count
        /// (0 = nothing to report). Changes no state.
        /// </summary>
        internal static int ReportDiscardLeakForRecordings(
            IEnumerable<Recording> discardedRecordings,
            IReadOnlyList<RouteEvent> routeEvents,
            bool rewindOrRpBacked,
            string context)
        {
            if (!TryComputeDiscardedWindow(discardedRecordings, out double minUT, out double maxUT))
                return 0;

            int leaked = SummarizePhysicalLeak(
                routeEvents, minUT, maxUT, rewindOrRpBacked, out string summary);
            if (leaked > 0)
                ParsekLog.Info("Route",
                    "[Rec-3 residual] " + summary + " (context=" + (context ?? "<none>") + ")");
            return leaked;
        }

        /// <summary>
        /// Compact one-line manifest description for the leak summary: resource
        /// name=amount pairs and/or an inventory item count.
        /// </summary>
        private static string DescribeManifest(RouteEvent a)
        {
            var sb = new StringBuilder();
            if (a.RouteResourceManifest != null && a.RouteResourceManifest.Count > 0)
            {
                bool first = true;
                foreach (KeyValuePair<string, double> kv in a.RouteResourceManifest)
                {
                    if (!first) sb.Append(", ");
                    sb.Append(kv.Key).Append('=').Append(kv.Value.ToString("F1", IC));
                    first = false;
                }
            }
            if (a.RouteInventoryManifest != null && a.RouteInventoryManifest.Count > 0)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(a.RouteInventoryManifest.Count).Append(" inventory item(s)");
            }
            if (sb.Length == 0)
                sb.Append("(no manifest)");
            return sb.ToString();
        }
    }
}
