using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Which half of an undock is the STATION, the half the other one leaves. Inside one tree a
    /// recording may only be stored relative to one with a lower
    /// <see cref="Recording.TreeOrder"/> (<see cref="AnchorDetector.IsRecordingAnchorDAGOrderEligible"/>),
    /// so the station half has to join the tree first: then the ship is recorded beside its station
    /// when it leaves, as it was when it came, whichever half the player keeps flying.
    ///
    /// <para>The evidence, first match wins: the Dock merge this undock parts, when its partner was
    /// no vessel of the tree (that partner stands in the world and is what the approach was recorded
    /// against); the vessel types; the origin a flight that began docked was bound to; the Dock
    /// merge's own order when both sides were recorded; the heavier half. Nothing decides: the
    /// focused half stays first. Pure over the tree and the two halves' snapshots.</para>
    /// </summary>
    internal static class UndockStationHalf
    {
        internal const string RuleOutsidePartner = "dock-partner-outside-the-flight";
        internal const string RuleVesselType = "vessel-type";
        internal const string RuleRouteOrigin = "start-docked-origin";
        internal const string RuleDockOrder = "dock-order";
        internal const string RuleMass = "heavier-half";
        internal const string RuleNone = "no-evidence";

        /// <summary>One half as it is after the undock.</summary>
        internal struct Half
        {
            internal ConfigNode Snapshot;
            internal double MassTonnes;
        }

        internal struct Decision
        {
            /// <summary>True when the second half given to <see cref="Decide"/> is the station.</summary>
            internal bool SecondIsStation;
            internal string Rule;
            internal string DockBranchPointId;
        }

        /// <summary>
        /// Decides between <paramref name="first"/> (the half that joins the tree first when nothing
        /// speaks against it) and <paramref name="second"/>. <paramref name="undocked"/> is the
        /// recording the undock ends; <paramref name="originRootPartUId"/> is the flightID of the
        /// start-docked origin's root part, 0 when the flight has none.
        /// </summary>
        internal static Decision Decide(
            RecordingTree tree, Recording undocked, Half first, Half second, uint originRootPartUId = 0u)
        {
            var firstParts = new HashSet<uint>(VesselSnapshotOps.CollectPartPersistentIds(first.Snapshot));
            var secondParts = new HashSet<uint>(VesselSnapshotOps.CollectPartPersistentIds(second.Snapshot));
            BranchPoint dock = FindPartedDock(tree, undocked, firstParts, secondParts,
                out bool secondIsAnchor, out bool partnerOutside);
            string dockId = dock?.Id;

            if (dock != null && partnerOutside)
                return Make(secondIsAnchor, RuleOutsidePartner, dockId);

            bool firstIsStationType = IsStationType(first.Snapshot);
            bool secondIsStationType = IsStationType(second.Snapshot);
            if (firstIsStationType != secondIsStationType)
                return Make(secondIsStationType, RuleVesselType, dockId);

            if (originRootPartUId != 0u)
            {
                bool inFirst = HoldsFlightId(first.Snapshot, originRootPartUId);
                bool inSecond = HoldsFlightId(second.Snapshot, originRootPartUId);
                if (inFirst != inSecond)
                    return Make(inSecond, RuleRouteOrigin, dockId);
            }

            if (dock != null)
                return Make(secondIsAnchor, RuleDockOrder, dockId);

            if (first.MassTonnes > 0.0 && second.MassTonnes > 0.0 && first.MassTonnes != second.MassTonnes)
                return Make(second.MassTonnes > first.MassTonnes, RuleMass, null);
            return Make(false, RuleNone, null);
        }

        /// <summary>The same between two recordings an <paramref name="undock"/> left, by what they were when they parted.</summary>
        internal static Decision DecideRecorded(RecordingTree tree, BranchPoint undock, Recording first, Recording second)
        {
            Recording undocked = null;
            if (undock.ParentRecordingIds != null && undock.ParentRecordingIds.Count > 0)
                tree.Recordings.TryGetValue(undock.ParentRecordingIds[0] ?? "", out undocked);
            return Decide(tree, undocked,
                new Half { Snapshot = first.GhostVisualSnapshot ?? first.VesselSnapshot },
                new Half { Snapshot = second.GhostVisualSnapshot ?? second.VesselSnapshot },
                undocked?.StartDockedOriginRootPartUId ?? 0u);
        }

        private static Decision Make(bool secondIsStation, string rule, string dockId)
            => new Decision { SecondIsStation = secondIsStation, Rule = rule, DockBranchPointId = dockId };

        internal static string FormatDecision(Decision decision, uint firstPid, uint secondPid)
        {
            var ic = CultureInfo.InvariantCulture;
            return $"stationPid={(decision.SecondIsStation ? secondPid : firstPid).ToString(ic)} " +
                $"shipPid={(decision.SecondIsStation ? firstPid : secondPid).ToString(ic)} " +
                $"rule={decision.Rule} dockBp={decision.DockBranchPointId ?? "(none)"}";
        }

        /// <summary>
        /// The newest Dock merge back from <paramref name="undocked"/> whose two sides are the two
        /// halves: every part of one side that is still here is in one half, every part of the other
        /// side in the other. A dock whose sides stay together (a visitor leaves a stack that holds
        /// both) is passed by. <paramref name="secondIsAnchor"/> names the side the approach was
        /// recorded against: the partner outside the tree, else the parent with the lower tree order.
        /// </summary>
        private static BranchPoint FindPartedDock(
            RecordingTree tree, Recording undocked, HashSet<uint> firstParts, HashSet<uint> secondParts,
            out bool secondIsAnchor, out bool partnerOutside)
        {
            secondIsAnchor = false;
            partnerOutside = false;
            if (tree?.BranchPoints == null || undocked == null || firstParts.Count == 0 || secondParts.Count == 0)
                return null;

            foreach (KeyValuePair<BranchPoint, Recording> merge in CollectDocksBack(tree, undocked))
            {
                var parents = new List<Recording>();
                foreach (string id in merge.Key.ParentRecordingIds)
                {
                    if (!string.IsNullOrEmpty(id) && tree.Recordings.TryGetValue(id, out Recording parent) && parent != null)
                        parents.Add(parent);
                }
                if (parents.Count == 0 || parents.Count > 2)
                    continue;

                HashSet<uint> side = PartsOf(parents[0]);
                HashSet<uint> otherSide;
                if (parents.Count == 2)
                {
                    otherSide = PartsOf(parents[1]);
                }
                else
                {
                    otherSide = PartsOf(merge.Value);
                    otherSide.ExceptWith(side);
                }

                bool sideIsFirst;
                if (Parts(side, otherSide, firstParts, secondParts))
                    sideIsFirst = true;
                else if (Parts(side, otherSide, secondParts, firstParts))
                    sideIsFirst = false;
                else
                    continue;

                partnerOutside = parents.Count == 1;
                bool sideIsAnchor = !partnerOutside && parents[0].TreeOrder < parents[1].TreeOrder;
                secondIsAnchor = sideIsAnchor != sideIsFirst;
                return merge.Key;
            }
            return null;
        }

        private static bool Parts(HashSet<uint> a, HashSet<uint> b, HashSet<uint> aHalf, HashSet<uint> bHalf)
            => aHalf.Overlaps(a) && !bHalf.Overlaps(a) && bHalf.Overlaps(b) && !aHalf.Overlaps(b);

        // The Dock merges among the ancestors of last, newest first, each with the recording it made.
        private static List<KeyValuePair<BranchPoint, Recording>> CollectDocksBack(RecordingTree tree, Recording last)
        {
            var docks = new List<KeyValuePair<BranchPoint, Recording>>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var open = new Queue<Recording>();
            open.Enqueue(last);
            while (open.Count > 0)
            {
                Recording rec = open.Dequeue();
                if (rec == null || !seen.Add(rec.RecordingId ?? ""))
                    continue;
                BranchPoint bp = string.IsNullOrEmpty(rec.ParentBranchPointId)
                    ? null
                    : tree.BranchPoints.Find(
                        b => b != null && string.Equals(b.Id, rec.ParentBranchPointId, StringComparison.Ordinal));
                if (bp?.ParentRecordingIds == null)
                {
                    open.Enqueue(ChainPredecessor(tree, rec));
                    continue;
                }
                if (bp.Type == BranchPointType.Dock)
                    docks.Add(new KeyValuePair<BranchPoint, Recording>(bp, rec));
                foreach (string id in bp.ParentRecordingIds)
                {
                    if (!string.IsNullOrEmpty(id) && tree.Recordings.TryGetValue(id, out Recording parent))
                        open.Enqueue(parent);
                }
            }
            docks.Sort((a, b) => b.Key.UT.CompareTo(a.Key.UT));
            return docks;
        }

        // A later piece of a recording cut by the optimizer names no branch point; the piece before it does.
        internal static Recording ChainPredecessor(RecordingTree tree, Recording rec)
        {
            if (string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex <= 0)
                return null;
            foreach (Recording other in tree.Recordings.Values)
            {
                if (other != null && other.ChainIndex == rec.ChainIndex - 1 && other.ChainBranch == rec.ChainBranch
                    && string.Equals(other.ChainId, rec.ChainId, StringComparison.Ordinal))
                    return other;
            }
            return null;
        }

        /// <summary>The part ids of a recording's two snapshots; empty when it has none.</summary>
        internal static HashSet<uint> PartsOf(Recording rec)
        {
            var parts = new HashSet<uint>(VesselSnapshotOps.CollectPartPersistentIds(rec?.GhostVisualSnapshot));
            parts.UnionWith(VesselSnapshotOps.CollectPartPersistentIds(rec?.VesselSnapshot));
            return parts;
        }

        private static bool IsStationType(ConfigNode snapshot)
        {
            string type = snapshot?.GetValue("type");
            return string.Equals(type, "Station", StringComparison.Ordinal)
                || string.Equals(type, "Base", StringComparison.Ordinal);
        }

        private static bool HoldsFlightId(ConfigNode snapshot, uint flightId)
        {
            string uid = flightId.ToString(CultureInfo.InvariantCulture);
            foreach (ConfigNode part in snapshot?.GetNodes("PART") ?? Array.Empty<ConfigNode>())
            {
                if (string.Equals(part.GetValue("uid"), uid, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }
    }
}
