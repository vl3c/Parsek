using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// A docked stay no recorded dock began, flown in several visits: the ship stood at its depot
    /// when the flight started, was loaded, was left there and was flown away later. Each visit is a
    /// recording of its own, and the one the undock ends opens with full tanks. The pair its first
    /// recording wrote down at its start (<see cref="RouteProofCapture.WriteStartDockedPairAtBirth"/>)
    /// still says what was aboard before the loading.
    /// </summary>
    internal static partial class RouteSplitStay
    {
        /// <summary>
        /// The same docked pair as the earliest recording of this stay found it, its start cargo
        /// included; null when <paramref name="undocked"/> is the only one that did. The way back goes
        /// over a switch, a kerbal out or in and a cut piece only, and both halves must hold the parts
        /// they held then: the two cargo lists are compared, so they must be of the same parts.
        /// <paramref name="stay"/> are the recordings from the undocked one back to that one. Pure.
        /// </summary>
        internal static StartDockedSeamPair FindPairAtStartOfStay(
            RecordingTree tree, Recording undocked, out List<Recording> stay)
        {
            stay = null;
            StartDockedSeamPair own = undocked?.RouteOriginProof?.StartDockedPair;
            if (own == null)
                return null;
            List<Recording> legs = CollectLegsBack(tree, undocked, out string end);
            if (end == "dock")
                return null;
            StartDockedSeamPair first = null;
            for (int i = 1; i < legs.Count && KeepsThePairDocked(tree, legs[i - 1]); i++)
            {
                StartDockedSeamPair pair = legs[i].RouteOriginProof?.StartDockedPair;
                if (pair == null)
                    continue;
                if (!IsSamePair(pair, own, withParts: true))
                    break;
                first = pair;
                stay = legs.GetRange(0, i + 1);
            }
            return first;
        }

        /// <summary>Whether <paramref name="later"/> goes on with the docked stay
        /// <paramref name="began"/> opened with. Pure.</summary>
        internal static bool IsOneStay(RecordingTree tree, Recording began, Recording later)
        {
            List<Recording> legs = CollectLegsBack(tree, later, out _);
            for (int i = 1; i < legs.Count && KeepsThePairDocked(tree, legs[i - 1]); i++)
                if (ReferenceEquals(legs[i], began))
                    return true;
            return false;
        }

        // Nothing but a kerbal comes or goes at these; an undock or a break may have parted the pair.
        private static bool KeepsThePairDocked(RecordingTree tree, Recording leg)
        {
            if (string.IsNullOrEmpty(leg.ParentBranchPointId))
                return true;
            BranchPoint entry = tree.BranchPoints?.Find(
                b => b != null && string.Equals(b.Id, leg.ParentBranchPointId, StringComparison.Ordinal));
            return entry != null && (entry.Type == BranchPointType.VesselSwitchContinuation
                || entry.Type == BranchPointType.EVA || entry.Type == BranchPointType.Board);
        }

        /// <summary>Whether two recordings found the same two ships docked, in either order: the same
        /// launch-unique root parts and, when asked, the same parts on each side. Pure.</summary>
        internal static bool IsSamePair(StartDockedSeamPair a, StartDockedSeamPair b, bool withParts)
        {
            if (a?.HalfA == null || a.HalfB == null || b?.HalfA == null || b.HalfB == null)
                return false;
            return (IsSameHalf(a.HalfA, b.HalfA, withParts) && IsSameHalf(a.HalfB, b.HalfB, withParts))
                || (IsSameHalf(a.HalfA, b.HalfB, withParts) && IsSameHalf(a.HalfB, b.HalfA, withParts));
        }

        private static bool IsSameHalf(StartDockedSeamHalf a, StartDockedSeamHalf b, bool withParts)
        {
            if (a.RootPartUId == 0u || a.RootPartUId != b.RootPartUId)
                return false;
            return !withParts || (a.PartPersistentIds != null && a.PartPersistentIds.Count > 0
                && b.PartPersistentIds != null
                && new HashSet<uint>(a.PartPersistentIds).SetEquals(b.PartPersistentIds));
        }

        /// <summary>
        /// Why what the two ships of a stay that was saved while docked hold at its undock is no
        /// exchange between them; null when nothing speaks against it. The same question as for a dock
        /// the flight recorded (<see cref="FindUnrecordedExchange"/>), asked of the pair's two cargo
        /// lists. <paramref name="bound"/> is the proof the undock bound.
        /// </summary>
        private static string FindUnrecordedLoading(
            RecordingTree tree, List<Recording> stay, StartDockedSeamPair first, RouteOriginProof bound,
            double undockUT, params ConfigNode[] undockSnapshots)
        {
            bool shipIsA = first.HalfA.RootPartUId == bound.StartDockedTransportRootPartUId;
            StartDockedSeamHalf ship = shipIsA ? first.HalfA : first.HalfB;
            StartDockedSeamHalf depot = shipIsA ? first.HalfB : first.HalfA;
            var window = new RouteConnectionWindow
            {
                DockUT = stay[stay.Count - 1].StartUT,
                UndockUT = undockUT,
                TransportPartPersistentIds = ship.PartPersistentIds,
                EndpointPartPersistentIds = depot.PartPersistentIds,
                DockTransportResources = ship.StartResources,
                DockEndpointResources = depot.StartResources,
                UndockTransportResources = HeldAtUndock(ship, undockSnapshots),
                UndockEndpointResources = HeldAtUndock(depot, undockSnapshots),
            };
            return FindUnrecordedExchange(tree, stay, window, window, anyPartLeft: false);
        }

        private static Dictionary<string, ResourceAmount> HeldAtUndock(StartDockedSeamHalf half, ConfigNode[] snapshots)
        {
            foreach (ConfigNode snapshot in snapshots)
            {
                List<uint> parts = VesselSnapshotOps.CollectPartPersistentIds(snapshot);
                if (parts != null && parts.Exists(half.PartPersistentIds.Contains))
                    return VesselSnapshotOps.ExtractResourceManifest(snapshot, half.PartPersistentIds);
            }
            return null;
        }

        /// <summary>
        /// Gives <paramref name="undocked"/> the proof the undock bound over the whole stay. False, and
        /// no origin at all, when the stay was saved in between and the cargo may be someone else's:
        /// then what the last visit alone saw is no answer either.
        /// </summary>
        private static bool AcceptWholeStay(
            RecordingTree tree, Recording undocked, List<Recording> stay, StartDockedSeamPair first,
            RouteOriginProof bound, double undockUT, Func<string, bool> isCommitted, string logTag,
            params ConfigNode[] undockSnapshots)
        {
            Recording began = stay[stay.Count - 1];
            string where = $"recording={undocked.RecordingId ?? "<none>"} stayBegan={began.RecordingId ?? "<none>"} " +
                $"legs={stay.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"fromUT={began.StartUT.ToString("R", CultureInfo.InvariantCulture)} " +
                $"ut={undockUT.ToString("R", CultureInfo.InvariantCulture)}";
            string unrecorded = bound.StartDockedOriginPickupValidated && isCommitted(began.RecordingId)
                ? FindUnrecordedLoading(tree, stay, first, bound, undockUT, undockSnapshots) : null;
            if (unrecorded != null)
            {
                ParsekLog.Info(logTag, $"RouteOriginProof of a split stay not bound: {unrecorded} {where}");
                return false;
            }
            undocked.RouteOriginProof = bound;
            ParsekLog.Info(logTag, $"RouteOriginProof of a split stay measured from its first recording: {where} " +
                $"pickup={bound.StartDockedOriginPickupKind}");
            return true;
        }
    }
}
