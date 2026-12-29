using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// How long a station approach's docking ship stands on the live station after its dock, and which
    /// recording is the ship once it has left (<see cref="LoopStationApproachPlan.DockedHoldEndUT"/>,
    /// <see cref="LoopStationApproachPlan.DockedHoldNextIndex"/>). Walks the recordings that hold ship and
    /// station together: the dock's merged child, its later chain pieces, and across every branch point at
    /// which the two stay together (another ship docking to the pair or leaving it, a kerbal going out). Pure over
    /// the tree and the committed list apart from the installed link rule.
    /// </summary>
    internal static class StationDockedHoldBuilder
    {
        /// <summary>How far apart two consecutive pieces may lie: a piece's own first sample comes a tick
        /// or two after the event that starts it.</summary>
        internal const double PieceGapSeconds = 1.0;

        /// <summary>
        /// Sets the port and the hold on <paramref name="plan"/>, or leaves it without one: no recorded place on the live
        /// station, or no docked piece among the members. Only pieces the approach hides while its station
        /// lives (<see cref="LoopStationApproachPlan.IsHiddenAfterDock"/>) are held over: another is drawn
        /// itself, with the ship in it.
        /// </summary>
        internal static void SetHold(
            LoopStationApproachPlan plan, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed)
        {
            Recording carrier = committed[plan.CarrierIndex];
            BranchPoint dock = tree?.BranchPoints == null ? null
                : StationApproachPlanBuilder.FindBranchPoint(tree, plan.DockBranchPointId);
            if (dock == null || !GhostPlaybackLogic.TryGetDockOffset(plan, carrier, out Vector3d dockedAt, out _))
                return;

            HashSet<uint> shipParts = UndockStationHalf.PartsOf(carrier);
            HashSet<uint> stationParts = null;
            double end = plan.DockUT;
            var walked = new HashSet<string>(StringComparer.Ordinal);
            Recording piece = Children(tree, dock).Find(r => IsHiddenMember(plan, windows, committed, r));
            if (piece != null)
            {
                ConfigNode pair = piece.GhostVisualSnapshot ?? piece.VesselSnapshot;
                plan.Port = new StationDockPort(pair, shipParts, pair, dockedAt);
            }
            while (piece != null && walked.Add(piece.RecordingId))
            {
                int index = StationApproachPlanBuilder.FindMemberIndex(windows, committed, piece.RecordingId);
                if (index < 0 || !plan.IsHiddenAfterDock(index) || windows[index].StartUT > end + PieceGapSeconds)
                    return;
                if (stationParts == null)
                {
                    stationParts = UndockStationHalf.PartsOf(piece);
                    stationParts.ExceptWith(shipParts);
                }
                end = Math.Max(end, windows[index].EndUT);
                plan.DockedHoldEndUT = end;
                if (windows[index].EndUT < piece.EndUT - PieceGapSeconds)
                    return; // the run is cut here
                Recording ship = NextWithShip(plan, tree, carrier, piece, shipParts, stationParts, out bool docked);
                if (ship == null)
                    return;
                if (docked)
                {
                    piece = ship;
                    continue;
                }
                int next = StationApproachPlanBuilder.FindMemberIndex(windows, committed, ship.RecordingId);
                if (next < 0)
                    return;
                // The engine draws a piece from its first own sample on, a tick or two into its window.
                double drawnFrom = Math.Max(windows[next].StartUT, PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(ship));
                if (Math.Abs(drawnFrom - end) <= PieceGapSeconds)
                {
                    plan.DockedHoldNextIndex = next;
                    plan.DockedHoldEndUT = drawnFrom;
                }
                return;
            }
        }

        private static bool IsHiddenMember(
            LoopStationApproachPlan plan,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed, Recording rec)
        {
            int index = StationApproachPlanBuilder.FindMemberIndex(windows, committed, rec.RecordingId);
            return index >= 0 && plan.IsHiddenAfterDock(index);
        }

        /// <summary>
        /// The recording that holds the ship after <paramref name="piece"/> ended, null when none is known,
        /// and whether the station is still on it. The parts decide where both vessels' are known: the ship
        /// is where most of the docking recording's parts are. Without them the event and the vessels'
        /// identities do: an undock parts the ship from the station when exactly one of its two halves is
        /// the station, or is the docking ship; at every other event the pair keeps its own identity.
        /// </summary>
        internal static Recording NextWithShip(
            LoopStationApproachPlan plan, RecordingTree tree, Recording carrier, Recording piece,
            HashSet<uint> shipParts, HashSet<uint> stationParts, out bool docked)
        {
            docked = true;
            if (!string.IsNullOrEmpty(piece.ChainId))
                foreach (Recording other in tree.Recordings.Values)
                    if (other != null && other.ChainBranch == piece.ChainBranch
                        && other.ChainIndex == piece.ChainIndex + 1
                        && string.Equals(other.ChainId, piece.ChainId, StringComparison.Ordinal))
                        return other;
            BranchPoint bp = string.IsNullOrEmpty(piece.ChildBranchPointId) ? null
                : StationApproachPlanBuilder.FindBranchPoint(tree, piece.ChildBranchPointId);
            if (bp == null)
                return null;
            List<Recording> children = Children(tree, bp);

            if (shipParts.Count > 0 && stationParts.Count > 0
                && children.Count > 0 && children.TrueForAll(c => UndockStationHalf.PartsOf(c).Count > 0))
            {
                Recording ship = WithMost(children, shipParts);
                docked = ship != null && ReferenceEquals(ship, WithMost(children, stationParts));
                return ship;
            }

            if (bp.Type != BranchPointType.Undock)
                return children.Count == 1 ? children[0] : Only(children, c => SameVessel(c, piece));
            docked = false;
            if (children.Count != 2)
                return null;
            Recording station = Only(children, c => MissionPeriodicity.IsSameAnchorIdentity(
                plan.StationPid, plan.StationGuid, c.VesselPersistentId, c.RecordedVesselGuid));
            return station != null
                ? children[ReferenceEquals(station, children[0]) ? 1 : 0]
                : Only(children, c => SameVessel(c, carrier));
        }

        private static bool SameVessel(Recording a, Recording b)
            => MissionPeriodicity.IsSameAnchorIdentity(
                b.VesselPersistentId, b.RecordedVesselGuid, a.VesselPersistentId, a.RecordedVesselGuid);

        private static Recording Only(List<Recording> among, Predicate<Recording> match)
        {
            List<Recording> found = among.FindAll(match);
            return found.Count == 1 ? found[0] : null;
        }

        private static Recording WithMost(List<Recording> among, HashSet<uint> parts)
        {
            Recording best = null;
            int most = 0;
            foreach (Recording rec in among)
            {
                HashSet<uint> own = UndockStationHalf.PartsOf(rec);
                own.IntersectWith(parts);
                if (own.Count <= most)
                    continue;
                most = own.Count;
                best = rec;
            }
            return best;
        }

        private static List<Recording> Children(RecordingTree tree, BranchPoint bp)
        {
            var children = new List<Recording>();
            if (bp?.ChildRecordingIds != null && tree.Recordings != null)
                foreach (string id in bp.ChildRecordingIds)
                    if (!string.IsNullOrEmpty(id) && tree.Recordings.TryGetValue(id, out Recording child)
                        && child != null && !child.IsDebris)
                        children.Add(child);
            return children;
        }
    }
}
