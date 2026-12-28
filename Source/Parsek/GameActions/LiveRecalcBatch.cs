using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// LEDGER-RECOVERY-RECALC-PER-SUBJECT: one ledger recalculation for a burst of live ledger
    /// writes that stock delivers inside one synchronous call.
    ///
    /// <para>
    /// A vessel recovery is one stock call (<see cref="RecoveryDispatchScope"/>): inside it stock
    /// submits every recovered science subject, pays the recovery funds, archives the crew's XP
    /// and completes progress nodes, and each of those ledger doors used to run a full live-event
    /// recalculation of the ledger as soon as its row was in. A long crewed mission brought back 60 subjects, and the Space Center hung
    /// for one walk per subject (about 13 s on a career of 1400 rows). A payment of the mod
    /// Kerbin Environmental Institute is such a burst too (<c>KerbinInstituteCompat</c>).
    /// </para>
    ///
    /// <para>
    /// While a batch is open, a live-event recalculation request is absorbed: the batch keeps
    /// the last request's event UT and reason and runs that one recalculation when the
    /// outermost batch closes. A walk recomputes every module from the whole ledger, so the
    /// walk the per-request sequence ran last (the last request, after every row was in) is
    /// the walk that decides the state it leaves, and the batch runs exactly that walk. Two
    /// things keep the order the same as the per-request sequence:
    /// <list type="bullet">
    /// <item>Any other recalculation that starts inside the batch (a commit walk, a
    /// clock-advance walk) first runs the absorbed one (<see cref="DrainBeforeOtherWalk"/>), so
    /// the absorbed walk never moves past it.</item>
    /// <item>A request is not absorbed while a once-per-save capture a walk makes from live
    /// state is still owed (the currency seeds, the pre-ledger progress and subject seeds, the
    /// contract adoption, an uninstall gap takeover; the ledger orchestrator's
    /// DescribeLiveRecalcCoalesceRefusal), because moving the
    /// walk would move the moment it reads live state. That request walks at once, as before,
    /// and the captures it makes let the rest of the batch coalesce.</item>
    /// </list>
    /// A clock-advance recalculation is never absorbed: it carries the clock crossing.
    /// </para>
    ///
    /// <para>
    /// The callers pass in the walk and the refusal reader, so this type names no ledger type
    /// and stays out of the orchestrator's dependency cycle.
    /// </para>
    /// </summary>
    internal static class LiveRecalcBatch
    {
        private const string Tag = "LedgerOrchestrator";

        private static int depth;
        private static string openSite;
        private static bool pending;
        private static double pendingEventUT;
        private static string pendingReason;
        private static int absorbedCount;
        private static readonly Dictionary<string, int> absorbedByReason =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly List<string> absorbedReasonOrder = new List<string>();
        private static bool draining;

        /// <summary>
        /// Test seam replacing the refusal reader the caller passes to <see cref="TryAbsorb"/>:
        /// returns the refusal reason, or null to coalesce. Cleared by
        /// <see cref="ResetForTesting"/>.
        /// </summary>
        internal static Func<string> CoalesceRefusalForTesting;

        internal static bool IsOpen => depth > 0;
        internal static bool HasPending => pending;
        internal static int PendingAbsorbedCount => absorbedCount;

        /// <summary>Opens a batch (nests); the outermost <see cref="End"/> runs the absorbed walk.</summary>
        internal static void Begin(string site)
        {
            depth++;
            if (depth == 1)
                openSite = string.IsNullOrEmpty(site) ? "(none)" : site;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Live-event recalc batch opened: site={0} depth={1}",
                string.IsNullOrEmpty(site) ? "(none)" : site, depth));
        }

        /// <summary>
        /// Closes the innermost batch. When it was the outermost, runs the absorbed
        /// recalculation, if any, through <paramref name="walk"/> (the live-event recalculation:
        /// event UT, reason). Never throws: a failed walk is logged, as a failed walk inside the
        /// stock callback that requested it was.
        /// </summary>
        internal static void End(string site, Action<double, string> walk)
        {
            if (depth == 0)
            {
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Live-event recalc batch close with none open: site={0}",
                    string.IsNullOrEmpty(site) ? "(none)" : site));
                return;
            }

            depth--;
            if (depth > 0)
            {
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Live-event recalc batch closed: site={0} depth={1} (outer batch still open)",
                    string.IsNullOrEmpty(site) ? "(none)" : site, depth));
                return;
            }

            string closedSite = openSite ?? "(none)";
            openSite = null;
            if (!HasPending)
            {
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Live-event recalc batch closed: site={0} absorbed=0 (no recalculation owed)",
                    closedSite));
                return;
            }

            Drain("batch-end", closedSite, walk);
        }

        /// <summary>
        /// Called first by the live-event recalculation. True when the request was absorbed
        /// into the open batch (the caller returns without walking); false when it must walk
        /// now. <paramref name="describeRefusal"/> answers why a request may not wait (null: it
        /// may); it is read only while a batch is open.
        /// </summary>
        internal static bool TryAbsorb(
            double eventUT, string reason, bool clockAdvance, Func<string> describeRefusal)
        {
            if (!IsOpen || draining || clockAdvance)
                return false;

            string refusal = ResolveCoalesceRefusal(describeRefusal);
            if (refusal != null)
            {
                // Walks now. A request absorbed before this one walks first
                // (DrainBeforeOtherWalk at the top of the walk), so the order is kept.
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Live-event recalc not coalesced: site={0} reason={1} refusal={2} - walking now",
                    openSite ?? "(none)", reason ?? "(none)", refusal));
                return false;
            }

            if (!HasPending)
            {
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Live-event recalc deferred to the end of the batch: site={0} firstReason={1} " +
                    "eventUT={2}",
                    openSite ?? "(none)", reason ?? "(none)",
                    eventUT.ToString("R", CultureInfo.InvariantCulture)));
            }

            pending = true;
            pendingEventUT = eventUT;
            pendingReason = reason;
            absorbedCount++;
            string key = reason ?? "(none)";
            int count;
            if (absorbedByReason.TryGetValue(key, out count))
            {
                absorbedByReason[key] = count + 1;
            }
            else
            {
                absorbedByReason[key] = 1;
                absorbedReasonOrder.Add(key);
            }
            return true;
        }

        /// <summary>
        /// Called at the top of every recalculation walk. A walk that starts while a request is
        /// absorbed (a commit, a clock advance, a refused request) runs the absorbed one first,
        /// so the batch never reorders walks.
        /// </summary>
        internal static void DrainBeforeOtherWalk(Action<double, string> walk)
        {
            if (!pending || draining)
                return;
            Drain("before-another-walk", openSite ?? "(none)", walk);
        }

        private static void Drain(string trigger, string site, Action<double, string> walk)
        {
            double ut = pendingEventUT;
            string reason = pendingReason;
            int absorbed = PendingAbsorbedCount;
            string byReason = FormatAbsorbedByReason();
            pending = false;
            pendingEventUT = 0.0;
            pendingReason = null;
            absorbedCount = 0;
            absorbedByReason.Clear();
            absorbedReasonOrder.Clear();

            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Coalesced live-event recalc: site={0} trigger={1} absorbed={2} reasons=[{3}] " +
                "eventUT={4} reason={5} - one walk for the batch",
                site, trigger, absorbed, byReason,
                ut.ToString("R", CultureInfo.InvariantCulture), reason ?? "(none)"));

            draining = true;
            try
            {
                if (walk == null)
                    throw new InvalidOperationException("no walk to run");
                walk(ut, reason);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Coalesced live-event recalc failed: site={0} trigger={1} absorbed={2} error={3}: {4}",
                    site, trigger, absorbed, ex.GetType().Name, ex.Message));
            }
            finally
            {
                draining = false;
            }
        }

        private static string ResolveCoalesceRefusal(Func<string> describeRefusal)
        {
            var seam = CoalesceRefusalForTesting;
            if (seam != null)
                return seam();
            return describeRefusal != null ? describeRefusal() : "no-refusal-reader";
        }

        private static string FormatAbsorbedByReason()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < absorbedReasonOrder.Count; i++)
            {
                string key = absorbedReasonOrder[i];
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(key).Append(" x")
                    .Append(absorbedByReason[key].ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Pure: why a live-event recalculation must not be moved to the end of the batch, or
        /// null to coalesce it. A once-per-save capture a walk makes from live state, still
        /// owed while its stock source exists, would be taken at another moment. A capture whose
        /// stock source is absent (sandbox has no funds, no science) cannot be taken inside one
        /// stock call, so it does not hold the batch back.
        /// </summary>
        internal static string DecideCoalesceRefusal(
            bool fundsSeedSettled,
            bool scienceSeedSettled,
            bool reputationSeedSettled,
            bool progressSeedSettled,
            bool subjectSeedSettled,
            bool contractAdoptionSettled,
            bool gapTakeoverOpen)
        {
            if (!fundsSeedSettled) return "funds-seed-owed";
            if (!scienceSeedSettled) return "science-seed-owed";
            if (!reputationSeedSettled) return "reputation-seed-owed";
            if (!progressSeedSettled) return "progress-seed-owed";
            if (!subjectSeedSettled) return "subject-seed-owed";
            if (!contractAdoptionSettled) return "contract-adoption-owed";
            if (gapTakeoverOpen) return "uninstall-gap-takeover-open";
            return null;
        }

        /// <summary>
        /// Clears a batch found open or holding a walk where none can be (a load, with no
        /// recovery scope open): a scope whose close never ran would otherwise hold every later
        /// live-event recalculation. The held walk is dropped, not run: the load walks the
        /// ledger itself. One Warn names what was found. Returns true when something was reset.
        /// </summary>
        internal static bool ResetIfLeaked(string site)
        {
            if (depth == 0 && !pending && !draining)
                return false;

            ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                "Live-event recalc batch found left open and reset: site={0} depth={1} openSite={2} " +
                "pending={3} absorbed={4} reasons=[{5}] draining={6} - the held walk is dropped, " +
                "the load walks the ledger",
                string.IsNullOrEmpty(site) ? "(none)" : site, depth, openSite ?? "(none)",
                pending, absorbedCount, FormatAbsorbedByReason(), draining));
            ClearState();
            return true;
        }

        internal static void ResetForTesting()
        {
            ClearState();
            CoalesceRefusalForTesting = null;
        }

        private static void ClearState()
        {
            depth = 0;
            openSite = null;
            pending = false;
            pendingEventUT = 0.0;
            pendingReason = null;
            absorbedCount = 0;
            absorbedByReason.Clear();
            absorbedReasonOrder.Clear();
            draining = false;
        }
    }
}
