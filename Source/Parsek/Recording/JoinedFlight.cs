using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One flight that was saved as several missions, read as the one mission it is (todo
    /// MINER-ROUTE-NOT-OFFERED). Up to 1.0.6 a look at another ship in the scene of the launch and
    /// back started a new mission for the ship: its launch is in one committed tree, its dock in the
    /// next. A supply route needs both. This reads such trees as one: the later mission starts where
    /// the earlier one ends, joined by the <see cref="BranchPointType.VesselSwitchContinuation"/> a
    /// switch back within one mission writes.
    /// <para>The result is a READ-ONLY view under an id of its own, the ids of its trees in flight
    /// order joined by <see cref="JoinedTreeId.Separator"/>. The recordings are the committed ones, but for the
    /// two at a seam, which are member-wise copies with the link set. Nothing committed changes and
    /// nothing of the view is saved: a route stores the id (<c>backingMissionTreeId</c>), which
    /// names the trees to join, so the view is the same on every load.</para>
    /// </summary>
    internal static class JoinedFlight
    {
        internal const string Tag = "JoinedFlight";

        /// <summary>A later mission starts at most this long before the earlier one ends.</summary>
        internal const double SeamToleranceSeconds = 0.5;

        /// <summary>A tank total written twice differs by its last digits only.</summary>
        internal const double CargoTolerance = 1e-3;

        /// <summary>A ship on the ground that starts within this of where it stood has not moved:
        /// a recording begins at the first change, so a take-off or a drive is a little under way.</summary>
        internal const double PlaceToleranceDegrees = 0.5;
        internal const double PlaceToleranceMeters = 1000.0;

        private const string SeamIdPrefix = "joined-";

        internal const string NotAContinuation = "not-a-continuation";
        internal const string NoEarlierMission = "no-earlier-mission";
        internal const string EarlierMissionReplaced = "earlier-mission-replaced";
        internal const string EarlierMissionEnded = "earlier-mission-has-another-end";
        internal const string ShipElsewhere = "ship-elsewhere-at-the-seam";
        internal const string CargoUnknown = "cargo-at-the-seam-unknown";
        internal const string CargoGained = "cargo-gained-between-missions";

        /// <summary>What a tree keeps of its own joins; valid while the committed set is the same.</summary>
        internal sealed class Memo
        {
            internal int StateVersion;
            internal int SupersedeVersion;
            internal int TreeCount;
            internal RecordingTree Whole;
            internal string Refusal;

            internal string ViewId;
            internal int ViewStateVersion;
            internal RecordingTree[] ViewParts;
            internal RecordingTree View;
        }

        /// <summary>
        /// The tree of <paramref name="trees"/> with this id, or the joined view when the id names
        /// several. Null when one of them is gone or no longer holds the ship at the seam.
        /// </summary>
        internal static RecordingTree Find(IReadOnlyList<RecordingTree> trees, string treeId)
        {
            if (trees == null || string.IsNullOrEmpty(treeId))
                return null;
            // A caller that tries one flight hands over the view itself (the trim's loop probe).
            RecordingTree whole = FindPlain(trees, treeId);
            if (whole != null || !JoinedTreeId.IsJoinedId(treeId))
                return whole;
            string[] ids = treeId.Split(JoinedTreeId.Separator);
            var parts = new RecordingTree[ids.Length];
            for (int i = 0; i < ids.Length; i++)
                if ((parts[i] = FindPlain(trees, ids[i])) == null)
                    return null;
            return ViewOf(parts, treeId);
        }

        private static RecordingTree FindPlain(IReadOnlyList<RecordingTree> trees, string treeId)
        {
            for (int i = 0; i < trees.Count; i++)
                if (trees[i] != null && string.Equals(trees[i].Id, treeId, StringComparison.Ordinal))
                    return trees[i];
            return null;
        }

        /// <summary>
        /// The whole flight <paramref name="tree"/> is the last part of, or null with
        /// <paramref name="refusal"/>. The earlier mission must be of the same launch (the vessel's
        /// launch id, never its craft id alone), end undocked and unwrecked before this one starts,
        /// with nothing flying on from there, and the ship must start here where it was left, with no
        /// more cargo than it had there: what it flew or took on in between was never recorded.
        /// </summary>
        internal static RecordingTree WholeFlightOf(
            RecordingTree tree, IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<RecordingSupersedeRelation> supersedes, out string refusal)
        {
            refusal = NotAContinuation;
            if (tree == null || trees == null || JoinedTreeId.IsJoinedId(tree.Id))
                return null;
            Memo memo = tree.JoinedFlightMemo ?? (tree.JoinedFlightMemo = new Memo { StateVersion = -1 });
            int supersedeVersion = EffectiveState.CurrentSupersedeStateVersion();
            if (memo.StateVersion == RecordingStore.StateVersion && memo.SupersedeVersion == supersedeVersion
                && memo.TreeCount == trees.Count
                && memo.Refusal != CargoUnknown)
            {
                refusal = memo.Refusal;
                return memo.Whole;
            }
            var parts = new List<RecordingTree> { tree };
            string why;
            for (RecordingTree at = tree;
                (at = EarlierPart(at, trees, supersedes, out why)) != null && !parts.Contains(at);)
                parts.Insert(0, at);
            refusal = parts.Count > 1 ? null : why;
            RecordingTree whole = null;
            if (parts.Count > 1)
            {
                var ids = new string[parts.Count];
                for (int i = 0; i < ids.Length; i++)
                    ids[i] = parts[i].Id;
                whole = ViewOf(parts.ToArray(), string.Join(JoinedTreeId.Separator.ToString(), ids));
            }
            memo.StateVersion = RecordingStore.StateVersion;
            memo.SupersedeVersion = supersedeVersion;
            memo.TreeCount = trees.Count;
            memo.Whole = whole;
            memo.Refusal = refusal;
            // The map and every ghost ask this for each tree: a mission that starts with its own launch says nothing.
            if (refusal == NotAContinuation)
                return null;
            ParsekLog.VerboseRateLimited(Tag, "whole-" + tree.Id + "|" + (whole?.Id ?? refusal),
                $"Whole flight of tree={tree.Id}: " + (whole != null
                    ? $"joined={whole.Id} recordings={whole.Recordings.Count.ToString(CultureInfo.InvariantCulture)}" +
                      (why != null && why != NotAContinuation && why != NoEarlierMission ? $" stoppedAt={why}" : "")
                    : $"none reason={refusal}"), 60.0);
            return whole;
        }

        /// <summary>Which committed trees are parts of one flight, and where the ship goes on over each
        /// seam. Valid for one state of the committed set (<see cref="GroupsOf"/>).</summary>
        internal sealed class Groups
        {
            internal static readonly Groups None = new Groups();

            internal readonly Dictionary<string, string> FlightByPart =
                new Dictionary<string, string>(StringComparer.Ordinal);
            internal readonly Dictionary<string, BranchPoint> SeamByTip =
                new Dictionary<string, BranchPoint>(StringComparer.Ordinal);

            /// <summary>The joined id of the flight <paramref name="treeId"/> is a part of, else null.</summary>
            internal string FlightOf(string treeId)
                => treeId != null && FlightByPart.TryGetValue(treeId, out string flight) ? flight : null;

            /// <summary>The branch point that leads from <paramref name="recordingId"/> into the later
            /// mission of the same flight, else null.</summary>
            internal BranchPoint SeamAfter(string recordingId)
                => recordingId != null && SeamByTip.TryGetValue(recordingId, out BranchPoint seam) ? seam : null;
        }

        private static IReadOnlyList<RecordingTree> groupsTrees;
        private static int groupsTreeCount;
        private static int groupsStateVersion;
        private static int groupsSupersedeVersion;
        private static Groups groups;

        internal static void ResetForTesting()
        {
            groupsTrees = null;
            groups = null;
        }

        /// <summary>
        /// The flights among <paramref name="trees"/> that were saved as several missions, each tree in
        /// at most one of them. Of two later missions that go on from the same earlier one, the one that
        /// starts first does; the other starts a flight of its own. Asked every frame: worked out once per
        /// state of the committed set.
        /// </summary>
        internal static Groups GroupsOf(
            IReadOnlyList<RecordingTree> trees, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (trees == null || trees.Count < 2)
                return Groups.None;
            int supersedeVersion = EffectiveState.CurrentSupersedeStateVersion();
            if (groups != null && ReferenceEquals(groupsTrees, trees) && groupsTreeCount == trees.Count
                && groupsStateVersion == RecordingStore.StateVersion && groupsSupersedeVersion == supersedeVersion)
                return groups;
            groups = BuildGroups(trees, supersedes);
            groupsTrees = trees;
            groupsTreeCount = trees.Count;
            groupsStateVersion = RecordingStore.StateVersion;
            groupsSupersedeVersion = supersedeVersion;
            return groups;
        }

        /// <summary>The seam at which the ship of <paramref name="rec"/> goes on in a later mission of the
        /// same flight, among the committed trees, else null. A recording with a link of its own has none.</summary>
        internal static BranchPoint SeamAfter(Recording rec)
            => rec == null || rec.IsDebris || !string.IsNullOrEmpty(rec.ChildBranchPointId) ? null
                : GroupsOf(RecordingStore.CommittedTrees, EffectiveState.CurrentSupersedesOrEmpty())
                    .SeamAfter(rec.RecordingId);

        /// <summary>
        /// The later flight that has the ship of <paramref name="rec"/> after its end and brings it back at
        /// its own, so that no real ship comes at this one: the recording its mark names, else the later
        /// mission of a flight saved as several. A seam often has no mark, because the mark is written only
        /// where a real ship Parsek had put back was flown on. Null when there is none.
        /// </summary>
        internal static string TakenOverBy(Recording rec)
            => rec == null ? null
                : !string.IsNullOrEmpty(rec.TerminalSpawnSupersededByRecordingId) ? rec.TerminalSpawnSupersededByRecordingId
                : SeamAfter(rec)?.ChildRecordingIds[0];

        private static Groups BuildGroups(
            IReadOnlyList<RecordingTree> trees, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var laterOf = new Dictionary<string, RecordingTree>(StringComparer.Ordinal);
            int forks = 0;
            for (int i = 0; i < trees.Count; i++)
            {
                RecordingTree tree = trees[i];
                Recording root = RootOf(tree);
                if (root == null || string.IsNullOrEmpty(tree.Id)
                    || WholeFlightOf(tree, trees, supersedes, out _) is not RecordingTree whole
                    || !EffectiveState.IsVisible(root, supersedes))
                    continue;
                string[] ids = whole.Id.Split(JoinedTreeId.Separator);
                string earlier = ids[ids.Length - 2];
                if (laterOf.TryGetValue(earlier, out RecordingTree first))
                {
                    forks++;
                    if (RootOf(first).StartUT <= root.StartUT)
                        continue;
                }
                laterOf[earlier] = tree;
            }
            if (laterOf.Count == 0)
                return Groups.None;

            var found = new Groups();
            var later = new HashSet<string>(StringComparer.Ordinal);
            foreach (RecordingTree tree in laterOf.Values)
                later.Add(tree.Id);
            int flights = 0;
            for (int i = 0; i < trees.Count; i++)
            {
                string id = trees[i]?.Id;
                if (string.IsNullOrEmpty(id) || later.Contains(id) || !laterOf.ContainsKey(id))
                    continue;
                var parts = new List<string> { id };
                while (laterOf.TryGetValue(parts[parts.Count - 1], out RecordingTree next) && !parts.Contains(next.Id))
                    parts.Add(next.Id);
                string flight = string.Join(JoinedTreeId.Separator.ToString(), parts.ToArray());
                RecordingTree view = Find(trees, flight);
                if (view == null)
                    continue;
                flights++;
                foreach (string part in parts)
                    found.FlightByPart[part] = flight;
                foreach (BranchPoint seam in Seams(view))
                    found.SeamByTip[seam.ParentRecordingIds[0]] = seam;
            }
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Flights saved as several missions: flights={0} missions={1} trees={2} forks={3}",
                flights, found.FlightByPart.Count, trees.Count, forks));
            return found;
        }

        /// <summary>
        /// Whether the flight a joined id names still goes on at every seam: its trees are there and no
        /// Re-Fly replaced the ship on either side. What else a join asks for cannot change any more.
        /// </summary>
        internal static bool Holds(
            IReadOnlyList<RecordingTree> trees, string treeId, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            RecordingTree view = JoinedTreeId.IsJoinedId(treeId) ? Find(trees, treeId) : null;
            if (view == null)
                return false;
            foreach (BranchPoint seam in Seams(view))
                if (!EffectiveState.IsVisible(view.Recordings[seam.ParentRecordingIds[0]], supersedes)
                    || !EffectiveState.IsVisible(view.Recordings[seam.ChildRecordingIds[0]], supersedes))
                    return false;
            return true;
        }

        private static IEnumerable<BranchPoint> Seams(RecordingTree view)
        {
            foreach (BranchPoint bp in view.BranchPoints)
                if (bp?.Id != null && bp.Id.StartsWith(SeamIdPrefix, StringComparison.Ordinal))
                    yield return bp;
        }

        private static RecordingTree EarlierPart(
            RecordingTree tree, IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<RecordingSupersedeRelation> supersedes, out string refusal)
        {
            refusal = NotAContinuation;
            Recording root = RootOf(tree);
            if (root == null || root.IsDebris || !string.IsNullOrEmpty(root.EvaCrewName)
                || !string.IsNullOrEmpty(root.ParentBranchPointId) || string.IsNullOrEmpty(root.RecordedVesselGuid)
                || !string.IsNullOrEmpty(root.LaunchSiteName)
                || string.Equals(root.StartSituation, "Prelaunch", StringComparison.OrdinalIgnoreCase))
                return null;

            refusal = NoEarlierMission;
            RecordingTree earlier = null;
            Recording tip = null;
            for (int i = 0; i < trees.Count; i++)
            {
                if (trees[i] == null || ReferenceEquals(trees[i], tree) || string.IsNullOrEmpty(trees[i].Id))
                    continue;
                Recording last = TipBefore(trees[i], root);
                if (last == null || (tip != null && last.EndUT <= tip.EndUT))
                    continue;
                earlier = trees[i];
                tip = last;
            }
            if (tip == null)
                return null;
            refusal = EarlierMissionReplaced;
            if (!EffectiveState.IsVisible(tip, supersedes))
                return null;
            refusal = EarlierMissionEnded;
            if (!EndsFlying(tip) || !string.IsNullOrEmpty(tip.ChildBranchPointId)
                || tip.EndUT > root.StartUT + SeamToleranceSeconds)
                return null;
            refusal = IsElsewhere(tip, root) ? ShipElsewhere : CargoAtTheSeam(tip, root);
            return refusal == null ? earlier : null;
        }

        // Left whole and on its own: not docked, boarded, recovered or destroyed.
        private static bool EndsFlying(Recording tip)
        {
            TerminalState? end = tip.TerminalStateValue;
            return end == TerminalState.Orbiting || end == TerminalState.SubOrbital
                || end == TerminalState.Landed || end == TerminalState.Splashed;
        }

        /// <summary>True when the ship starts the later mission where the earlier one cannot have left
        /// it: on the ground after an orbit, in orbit after a landing, or on other ground. A burn in
        /// orbit starts a recording of its own, so an orbit is not compared; unread, it is not moved.</summary>
        internal static bool IsElsewhere(Recording tip, Recording root)
        {
            bool leftDown = tip.TerminalStateValue == TerminalState.Landed
                || tip.TerminalStateValue == TerminalState.Splashed;
            string starts = root.StartSituation;
            bool startsDown = string.Equals(starts, "Landed", StringComparison.OrdinalIgnoreCase)
                || string.Equals(starts, "Splashed", StringComparison.OrdinalIgnoreCase);
            if (!leftDown)
                return startsDown;
            if (string.Equals(starts, "Orbiting", StringComparison.OrdinalIgnoreCase)
                || string.Equals(starts, "Escaping", StringComparison.OrdinalIgnoreCase))
                return true;
            if (!tip.TerminalPosition.HasValue || root.Points == null || root.Points.Count == 0
                || FlatPointFrameDispatch.Classify(root.TrackSections, root.Points[0], out TrajectoryPoint at)
                    == FlatPointFrame.RelativeNoShadow)
                return false;
            SurfacePosition left = tip.TerminalPosition.Value;
            if (!string.IsNullOrEmpty(left.body) && !string.IsNullOrEmpty(at.bodyName)
                && !string.Equals(left.body, at.bodyName, StringComparison.Ordinal))
                return true;
            const double Rad = Math.PI / 180.0;
            double cos = Math.Sin(left.latitude * Rad) * Math.Sin(at.latitude * Rad)
                + Math.Cos(left.latitude * Rad) * Math.Cos(at.latitude * Rad)
                * Math.Cos((left.longitude - at.longitude) * Rad);
            return Math.Acos(Math.Max(-1.0, Math.Min(1.0, cos))) / Rad > PlaceToleranceDegrees
                || Math.Abs(left.altitude - at.altitude) > PlaceToleranceMeters;
        }

        /// <summary>The first recording of each later mission in a joined view; none for a plain tree.</summary>
        internal static IEnumerable<Recording> LaterRoots(RecordingTree view)
        {
            if (view?.BranchPoints == null || !JoinedTreeId.IsJoinedId(view.Id))
                yield break;
            foreach (BranchPoint bp in view.BranchPoints)
                if (bp?.Id != null && bp.Id.StartsWith(SeamIdPrefix, StringComparison.Ordinal)
                    && view.Recordings.TryGetValue(bp.ChildRecordingIds[0], out Recording root))
                    yield return root;
        }

        private static Recording RootOf(RecordingTree tree)
            => tree?.Recordings != null && !string.IsNullOrEmpty(tree.RootRecordingId)
                && tree.Recordings.TryGetValue(tree.RootRecordingId, out Recording root) ? root : null;

        /// <summary>The last recording <paramref name="tree"/> has of the ship of
        /// <paramref name="root"/> that starts before it; null for another launch's tree. The launch id alone
        /// says so: a ship a replay put back and the player flew on has another vessel number.</summary>
        private static Recording TipBefore(RecordingTree tree, Recording root)
        {
            Recording tip = null;
            if (tree.Recordings == null)
                return null;
            foreach (KeyValuePair<string, Recording> kv in tree.Recordings)
            {
                Recording rec = kv.Value;
                if (rec == null || rec.IsDebris
                    || !VesselLaunchIdentity.GuidsPositivelySameIdentity(rec.RecordedVesselGuid, root.RecordedVesselGuid)
                    || !(rec.StartUT < root.StartUT))
                    continue;
                if (tip == null || rec.EndUT > tip.EndUT
                    || (rec.EndUT == tip.EndUT && rec.StartUT > tip.StartUT))
                    tip = rec;
            }
            return tip;
        }

        /// <summary>Null when the ship starts the later mission with no more of anything than it
        /// ended the earlier one with. A manifest is absent where a recording was split; the ship as
        /// it ended says the same. A load past the recording's end drops that ship from memory
        /// (<c>OnLoadPhaseAutoUnreserveCrewPastEndUT</c>), so it is read from its file then.</summary>
        internal static string CargoAtTheSeam(Recording tip, Recording root)
        {
            bool storedParts = root.StartInventory != null && root.StartInventory.Count > 0;
            Dictionary<string, ResourceAmount> has = root.StartResources ?? ResourcesAboard(root.GhostVisualSnapshot);
            if (has == null)
                return CargoUnknown;
            if (has.Count == 0 && !storedParts)
                return null;
            ConfigNode ended = tip.EndResources == null || (storedParts && tip.EndInventory == null)
                ? RecordingSidecarStore.ReadVesselSnapshotWithoutKeeping(tip) : null;
            Dictionary<string, ResourceAmount> had = tip.EndResources ?? ResourcesAboard(ended);
            if (had == null && has.Count > 0)
                return CargoUnknown;
            foreach (KeyValuePair<string, ResourceAmount> kv in has)
            {
                had.TryGetValue(kv.Key, out ResourceAmount before);
                if (kv.Value.amount > before.amount + Math.Max(CargoTolerance, before.amount * 1e-6))
                    return CargoGained;
            }
            if (!storedParts)
                return null;
            Dictionary<string, InventoryItem> stored = tip.EndInventory;
            if (stored == null)
            {
                if (ended == null)
                    return CargoUnknown;
                stored = VesselSnapshotOps.ExtractInventoryManifest(ended, out int _);
            }
            foreach (KeyValuePair<string, InventoryItem> kv in root.StartInventory)
            {
                InventoryItem before = default(InventoryItem);
                stored?.TryGetValue(kv.Key, out before);
                if (kv.Value.count > before.count)
                    return CargoGained;
            }
            return null;
        }

        // A ship with no tank and no battery has an empty manifest, which a recording stores as none at all: the
        // ship itself tells that from a ship nobody can read, which is null here.
        private static Dictionary<string, ResourceAmount> ResourcesAboard(ConfigNode ship)
            => ship == null || ship.GetNodes("PART").Length == 0 ? null
                : VesselSnapshotOps.ExtractResourceManifest(ship) ?? new Dictionary<string, ResourceAmount>();

        // The loop clocks and the map ask for the view every frame.
        private static RecordingTree ViewOf(RecordingTree[] parts, string viewId)
        {
            RecordingTree last = parts[parts.Length - 1];
            Memo memo = last.JoinedFlightMemo ?? (last.JoinedFlightMemo = new Memo { StateVersion = -1 });
            if (memo.View != null && memo.ViewStateVersion == RecordingStore.StateVersion
                && string.Equals(memo.ViewId, viewId, StringComparison.Ordinal) && SameParts(memo.ViewParts, parts))
            {
                FollowRenames(memo.View, parts);
                return memo.View;
            }
            memo.View = Build(parts, viewId);
            memo.ViewId = viewId;
            memo.ViewParts = parts;
            memo.ViewStateVersion = RecordingStore.StateVersion;
            return memo.View;
        }

        // A rename moves no StateVersion, and the seam recordings are copies.
        private static void FollowRenames(RecordingTree view, RecordingTree[] parts)
        {
            view.TreeName = parts[0].TreeName;
            for (int i = 0; i < view.BranchPoints.Count; i++)
            {
                if (view.BranchPoints[i].Id == null || !view.BranchPoints[i].Id.StartsWith(SeamIdPrefix, StringComparison.Ordinal))
                    continue;
                FollowName(view, parts, view.BranchPoints[i].ParentRecordingIds[0]);
                FollowName(view, parts, view.BranchPoints[i].ChildRecordingIds[0]);
            }
        }

        private static void FollowName(RecordingTree view, RecordingTree[] parts, string id)
        {
            for (int p = 0; p < parts.Length; p++)
                if (parts[p].Recordings.TryGetValue(id, out Recording committed))
                    view.Recordings[id].VesselName = committed.VesselName;
        }

        private static bool SameParts(RecordingTree[] a, RecordingTree[] b)
        {
            if (a == null || a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
                if (!ReferenceEquals(a[i], b[i]))
                    return false;
            return true;
        }

        private static RecordingTree Build(RecordingTree[] parts, string viewId)
        {
            RecordingTree first = parts[0];
            RecordingTree last = parts[parts.Length - 1];
            var view = new RecordingTree
            {
                Id = viewId,
                TreeName = first.TreeName,
                RootRecordingId = first.RootRecordingId,
                ActiveRecordingId = last.ActiveRecordingId,
                AutoGeneratedRootGroupName = first.AutoGeneratedRootGroupName,
                AutoGeneratedDebrisGroupName = first.AutoGeneratedDebrisGroupName,
                AutoGeneratedCrewGroupName = first.AutoGeneratedCrewGroupName,
                TreeFormatVersion = last.TreeFormatVersion,
            };
            for (int p = 0; p < parts.Length; p++)
            {
                RecordingTree part = parts[p];
                foreach (KeyValuePair<string, Recording> kv in part.Recordings)
                    view.Recordings[kv.Key] = kv.Value;
                if (part.BranchPoints != null)
                    view.BranchPoints.AddRange(part.BranchPoints);
                if (part.BackgroundMap != null)
                    foreach (KeyValuePair<uint, string> kv in part.BackgroundMap)
                        view.BackgroundMap[kv.Key] = kv.Value;
                if (part.RecordedVesselPids != null)
                    view.RecordedVesselPids.UnionWith(part.RecordedVesselPids);
                if (part.MergePartnerCoastEvidence != null)
                {
                    view.MergePartnerCoastEvidence = view.MergePartnerCoastEvidence
                        ?? new Dictionary<string, TakeoverCoastEvidence>();
                    foreach (KeyValuePair<string, TakeoverCoastEvidence> kv in part.MergePartnerCoastEvidence)
                        view.MergePartnerCoastEvidence[kv.Key] = kv.Value;
                }
                if (p > 0 && !LinkSeam(view, parts[p - 1], RootOf(part)))
                {
                    ParsekLog.WarnRateLimited(Tag, "seam-" + viewId,
                        $"Joined flight {viewId}: tree={part.Id} no longer continues tree={parts[p - 1].Id}; not joined", 60.0);
                    return null;
                }
            }
            return view;
        }

        private static bool LinkSeam(RecordingTree view, RecordingTree earlier, Recording root)
        {
            Recording tip = root != null ? TipBefore(earlier, root) : null;
            if (tip == null || !string.IsNullOrEmpty(tip.ChildBranchPointId)
                || !string.IsNullOrEmpty(root.ParentBranchPointId))
                return false;
            var seam = new BranchPoint
            {
                // Derived, so the interval keys a route stores name the same seam on every load.
                Id = SeamIdPrefix + root.RecordingId,
                UT = root.StartUT,
                Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { tip.RecordingId },
                ChildRecordingIds = new List<string> { root.RecordingId },
            };
            // The tip may itself be the start of the mission before: link the copy the view has.
            view.Recordings[tip.RecordingId] = view.Recordings[tip.RecordingId]
                .CreateReadViewWithLinks(view.Recordings[tip.RecordingId].ParentBranchPointId, seam.Id);
            view.Recordings[root.RecordingId] = root.CreateReadViewWithLinks(seam.Id, root.ChildBranchPointId);
            view.BranchPoints.Add(seam);
            return true;
        }
    }
}
