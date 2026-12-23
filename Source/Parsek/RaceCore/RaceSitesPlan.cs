using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Which space centers stand on Kerbin: stock's alone (the default value), or a race's site
    /// table with the working one at <see cref="HomeSlot"/>. Two races with the same table and home
    /// slot want the same Kerbin, so the race's id is not part of it.
    /// </summary>
    internal readonly struct SitesState
    {
        internal static readonly SitesState Stock = default(SitesState);

        internal readonly string SiteTableId;
        internal readonly int HomeSlot;

        internal SitesState(string siteTableId, int homeSlot)
        {
            SiteTableId = siteTableId;
            HomeSlot = homeSlot;
        }

        internal bool IsStock => SiteTableId == null;

        internal bool SameAs(SitesState other)
            => SiteTableId == other.SiteTableId && HomeSlot == other.HomeSlot;

        /// <summary><c>stock</c>, or <c>table/slot</c>.</summary>
        public override string ToString()
            => IsStock ? "stock" : SiteTableId + "/" + HomeSlot.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>What a scene request asks of the sites.</summary>
    internal enum SitesAction
    {
        Nothing = 0,
        Apply,
        Restore,
        /// <summary>Another race's sites: stock first, so apply always starts from stock.</summary>
        RestoreThenApply,
        /// <summary>The wanted sites cannot be set up. Kerbin stays as it is, or is stock again after a
        /// step that failed; the load itself is what has to be refused.</summary>
        Refuse,
    }

    /// <summary>The pure reconcile decision: what to do, and the state once it is done.</summary>
    internal readonly struct SitesDecision
    {
        internal readonly SitesAction Action;
        internal readonly SitesState Result;

        /// <summary>Why it refuses; null for every other action.</summary>
        internal readonly string Reason;

        internal SitesDecision(SitesAction action, SitesState result, string reason)
        {
            Action = action;
            Result = result;
            Reason = reason;
        }
    }

    /// <summary>Compares the sites that stand with the ones the game being entered wants.</summary>
    internal static class RaceSitesPlan
    {
        internal const string ReasonUnknownTable = "unknown-site-table";
        /// <summary>Followed by the difference (<see cref="KerbinFingerprint.FindDifference"/>).</summary>
        internal const string ReasonKerbinChanged = RaceSetupReasons.KerbinChanged;
        /// <summary>Followed by the step that failed and why.</summary>
        internal const string ReasonSetupFailed = "site-setup-failed";

        internal static SitesDecision Decide(SitesState applied, SitesState wanted)
        {
            if (!wanted.IsStock && SiteTable.Get(wanted.SiteTableId) == null)
                return new SitesDecision(SitesAction.Refuse, applied, ReasonUnknownTable);
            if (applied.SameAs(wanted))
                return new SitesDecision(SitesAction.Nothing, applied, null);
            SitesAction action = wanted.IsStock ? SitesAction.Restore
                : applied.IsStock ? SitesAction.Apply
                : SitesAction.RestoreThenApply;
            return new SitesDecision(action, wanted, null);
        }
    }
}
