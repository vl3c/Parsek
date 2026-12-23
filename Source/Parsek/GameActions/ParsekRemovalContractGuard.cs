using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Keeps stock's vessel-loss contract checks away from a vessel Parsek removes for the
    /// timeline (todo REWIND-RESTORED-WORLD-PHASE-3 item 3). A claimed-vessel hold
    /// (<c>ClaimedVesselRemoval</c>, also reached by the ghost-chain hold and the Re-Fly start's
    /// invoke hold) and the Re-Fly sibling strip (<c>PostLoadStripper</c>) remove a LIVE vessel
    /// with <c>Vessel.Die()</c>, which (KSP 1.12.5 decompile) fires <c>onVesselWillDestroy</c>
    /// at once and <c>onVesselDestroy</c> from the vessel's <c>OnDestroy</c> at the end of the
    /// frame. Stock contracts read both as the vessel being lost:
    /// <c>FinePrint.ScenarioContractEvents</c> queues a specific-vessel scan (station / base /
    /// satellite contracts fail when their target is gone), and
    /// <c>OrbitalConstructionContract</c>, <c>RoverConstructionContract</c> and
    /// <c>VesselRepairContract</c> <c>Fail()</c> when their prebuilt vessel dies, each with its
    /// penalty. The vessel is not lost on the timeline, so those two triggers are skipped for
    /// the removal this guard was told about.
    /// The key is the dying vessel OBJECT, compared by reference, together with its launch
    /// guid: a removal is one Vessel instance, and both triggers fire for that instance. The
    /// guid alone is not enough, because a respawn with <c>preserveIdentity</c> (the ghost-chain
    /// tip, the stale-vessel restore, the failed-despawn restore) brings the same guid back on
    /// a NEW Vessel instance, and a real loss of that one must reach stock. A load that
    /// later finds the target missing (<c>SpecificVesselParameter.OnLoad</c>) is answered by
    /// <c>ContractVesselIdentity</c> (the re-spawned vessel) and <c>ContractTargetHold</c> (one
    /// the timeline still brings back).
    /// </summary>
    internal static class ParsekRemovalContractGuard
    {
        internal const string Tag = "ContractGuard";

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            internal static readonly ReferenceComparer Instance = new ReferenceComparer();
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
        }

        /// <summary>A fresh removal table keyed by vessel instance (reference identity).</summary>
        internal static Dictionary<object, Guid> NewRemovalTable()
            => new Dictionary<object, Guid>(ReferenceComparer.Instance);

        private static readonly Dictionary<object, Guid> removedVessels = NewRemovalTable();

        /// <summary>
        /// Pure: skip the stock trigger only for the very vessel instance Parsek removed, and
        /// only while its launch guid is the one noted at the removal. Another instance with the
        /// same guid (a respawn) is never skipped.
        /// </summary>
        internal static bool ShouldSkipStockVesselLoss(
            object vesselInstance, Guid vesselId, IDictionary<object, Guid> parsekRemoved)
        {
            if (vesselInstance == null || vesselId == Guid.Empty || parsekRemoved == null)
                return false;
            Guid noted;
            return parsekRemoved.TryGetValue(vesselInstance, out noted) && noted == vesselId;
        }

        /// <summary>Records a vessel instance Parsek is about to remove (call before <c>Die()</c>).</summary>
        internal static void NoteRemoval(object vesselInstance, Guid vesselId, uint pid, string context)
        {
            if (vesselInstance == null || vesselId == Guid.Empty)
                return;
            removedVessels[vesselInstance] = vesselId;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Parsek removal noted for stock contract checks ({0}): pid={1} vesselId={2}",
                context ?? "(none)", pid, vesselId.ToString("N")));
        }

        /// <summary>
        /// Pure: a removal whose <c>Die()</c> threw is forgotten when the vessel did not reach
        /// its dead state (stock sets <c>Vessel.state = DEAD</c> inside <c>Die()</c>, after the
        /// will-destroy event): the vessel is still in the world, so a later real loss of it
        /// must reach stock.
        /// </summary>
        internal static bool ShouldForgetFailedRemoval(bool vesselReachedDeadState) => !vesselReachedDeadState;

        /// <summary>Called when a noted removal's <c>Die()</c> threw.</summary>
        internal static void OnRemovalFailed(object vesselInstance, bool vesselReachedDeadState, uint pid, string context)
        {
            if (vesselInstance == null || !ShouldForgetFailedRemoval(vesselReachedDeadState))
                return;
            if (removedVessels.Remove(vesselInstance))
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Parsek removal forgotten for stock contract checks ({0}): pid={1} - Die() threw and the " +
                    "vessel is still alive",
                    context ?? "(none)", pid));
        }

        /// <summary>The live answer for a stock trigger; logs one Info per skipped trigger.</summary>
        internal static bool ShouldSkip(object vesselInstance, Guid vesselId, uint pid, string vesselName, string trigger)
        {
            if (!ShouldSkipStockVesselLoss(vesselInstance, vesselId, removedVessels))
                return false;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Stock contract vessel-loss check skipped: trigger={0} pid={1} name=\"{2}\" vesselId={3} " +
                "- Parsek removed the vessel for the timeline; it is not lost",
                trigger ?? "(none)", pid, vesselName ?? "(null)", vesselId.ToString("N")));
            return true;
        }

        /// <summary>Quiet form of <see cref="ShouldSkip"/>: did Parsek remove this vessel instance?</summary>
        internal static bool IsParsekRemoval(object vesselInstance, Guid vesselId)
            => ShouldSkipStockVesselLoss(vesselInstance, vesselId, removedVessels);

        internal static int NotedCountForTesting => removedVessels.Count;

        internal static void ResetForLoad() => removedVessels.Clear();

        internal static void ResetForTesting() => removedVessels.Clear();
    }
}
