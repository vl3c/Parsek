using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Keeps stock's vessel-loss contract checks away from a vessel Parsek removes for the
    /// timeline (todo REWIND-RESTORED-WORLD-PHASE-3 item 4). A claimed-vessel hold
    /// (<c>ClaimedVesselRemoval</c>, the Re-Fly start's invoke hold) and the Re-Fly sibling
    /// strip (<c>PostLoadStripper</c>) remove a LIVE vessel with <c>Vessel.Die()</c>, which
    /// (KSP 1.12.5 decompile) fires <c>onVesselWillDestroy</c> at once and
    /// <c>onVesselDestroy</c> from the vessel's <c>OnDestroy</c> at the end of the frame.
    /// Stock contracts read both as the vessel being lost: <c>FinePrint.ScenarioContractEvents</c>
    /// queues a specific-vessel scan (station / base / satellite contracts fail when their
    /// target is gone), and <c>OrbitalConstructionContract</c>, <c>RoverConstructionContract</c>
    /// and <c>VesselRepairContract</c> <c>Fail()</c> when their prebuilt vessel dies, each with
    /// its penalty. The vessel is not lost on the timeline: it is held until its recording
    /// replays it, so those two triggers are skipped for a vessel this guard was told about.
    /// The vessel's launch guid is the key (a removed guid never comes back: every Parsek
    /// spawn regenerates it). A save-file load later may still find the target missing
    /// (<c>SpecificVesselParameter.OnLoad</c>): that is the held-vessel identity question the
    /// todo keeps open.
    /// </summary>
    internal static class ParsekRemovalContractGuard
    {
        internal const string Tag = "ContractGuard";

        private static readonly HashSet<Guid> removedVesselIds = new HashSet<Guid>();

        /// <summary>Pure: skip the stock trigger when the dying vessel is one Parsek removed.</summary>
        internal static bool ShouldSkipStockVesselLoss(Guid vesselId, ICollection<Guid> parsekRemoved)
        {
            return vesselId != Guid.Empty && parsekRemoved != null && parsekRemoved.Contains(vesselId);
        }

        /// <summary>Records a vessel Parsek is about to remove (call before <c>Die()</c>).</summary>
        internal static void NoteRemoval(Guid vesselId, uint pid, string context)
        {
            if (vesselId == Guid.Empty)
                return;
            if (removedVesselIds.Add(vesselId))
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Parsek removal noted for stock contract checks ({0}): pid={1} vesselId={2}",
                    context ?? "(none)", pid, vesselId.ToString("N")));
        }

        /// <summary>The live answer for a stock trigger; logs one Info per skipped trigger.</summary>
        internal static bool ShouldSkip(Guid vesselId, uint pid, string vesselName, string trigger)
        {
            if (!ShouldSkipStockVesselLoss(vesselId, removedVesselIds))
                return false;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Stock contract vessel-loss check skipped: trigger={0} pid={1} name=\"{2}\" vesselId={3} " +
                "- Parsek removed the vessel for the timeline; it is not lost",
                trigger ?? "(none)", pid, vesselName ?? "(null)", vesselId.ToString("N")));
            return true;
        }

        internal static void ResetForLoad() => removedVesselIds.Clear();

        internal static void ResetForTesting() => removedVesselIds.Clear();
    }
}
