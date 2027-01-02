using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// How the flights that count hang together, out of the missions: which are of one ship, which came up with one launch, who docked with
    /// whom. <see cref="ShipJoin"/> knows nothing of missions and gets this as plain data.
    /// </summary>
    internal sealed class FlightLinkReader
    {
        private readonly FlightLinks links = new FlightLinks();
        private readonly List<RecordingTree> missions;
        private readonly Dictionary<Recording, HashSet<uint>> parts;
        private readonly Dictionary<string, FlightLink> flightOf = new Dictionary<string, FlightLink>(StringComparer.Ordinal);
        private readonly Dictionary<string, Recording> recordingOf = new Dictionary<string, Recording>(StringComparer.Ordinal);
        private readonly Dictionary<string, BranchPoint> branchOf = new Dictionary<string, BranchPoint>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> flightsOfShip = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> launchOfShip = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <param name="missions">As they were committed.</param>
        /// <param name="supersedes">Which flights a Re-Fly replaced.</param>
        /// <param name="guidLinks"><see cref="VesselNameStore.GuidLinks"/>; null for none.</param>
        internal static FlightLinks Of(IEnumerable<RecordingTree> missions, IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IEnumerable<KeyValuePair<string, string>> guidLinks = null)
        {
            IEnumerator<FlightLinks> steps = Steps(missions, supersedes, guidLinks);
            while (steps.MoveNext() && steps.Current == null)
            {
            }
            return steps.Current;
        }

        /// <summary><see cref="Of"/>, a mission or two a step: null until the last one, which has the links.</summary>
        internal static IEnumerator<FlightLinks> Steps(IEnumerable<RecordingTree> missions, IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IEnumerable<KeyValuePair<string, string>> guidLinks)
        {
            var counting = new List<RecordingTree>();
            var parts = new Dictionary<Recording, HashSet<uint>>();
            foreach (RecordingTree tree in missions.Where(t => t?.Recordings != null).OrderBy(t => t.Id, StringComparer.Ordinal).ToList())
            {
                counting.Add(MissionCountingFlight.Of(tree, MissionStructureBuilder.Build(tree), supersedes).Tree);
                // To read them out of every saved craft is most of the work of telling the ships apart, which is one step.
                foreach (Recording rec in counting[counting.Count - 1].Recordings.Values)
                    parts[rec] = VesselIdentity.PartPids(rec);
                yield return null;
            }
            var reader = new FlightLinkReader(counting, parts);
            VesselIdentity.Resolution ships = VesselIdentity.Resolve(counting, null, guidLinks, rec => parts[rec]);
            yield return null;
            reader.AddFlights(ships);
            yield return null;
            reader.AddLaunches();
            foreach (RecordingTree tree in counting)
            {
                yield return null;
                reader.AddBranches(tree);
            }
            yield return reader.links;
        }

        private FlightLinkReader(List<RecordingTree> missions, Dictionary<Recording, HashSet<uint>> parts)
        {
            this.parts = parts;
            this.missions = missions;
        }

        private void AddLaunches()
        {
            foreach (RecordingTree tree in missions)
            {
                foreach (BranchPoint branch in tree.BranchPoints ?? new List<BranchPoint>())
                {
                    if (!string.IsNullOrEmpty(branch?.Id))
                        branchOf[branch.Id] = branch;
                }
            }
            for (int i = 0; i < links.Flights.Count; i++)
            {
                FlightLink link = links.Flights[i];
                link.LaunchId = LaunchOf(link.CraftKey, new HashSet<string>(StringComparer.Ordinal));
                links.Flights[i] = flightOf[link.RecordingId] = link;
            }
        }

        private void AddFlights(VesselIdentity.Resolution ships)
        {
            Dictionary<string, double> firstStarts = RaceExportSource.FirstStarts(missions.SelectMany(t => t.Recordings.Values).ToList());
            foreach (RecordingTree tree in missions)
            {
                foreach (Recording rec in tree.Recordings.Values.OrderBy(r => r.StartUT).ThenBy(r => r.RecordingId, StringComparer.Ordinal))
                {
                    if (flightOf.ContainsKey(rec.RecordingId))
                        continue;
                    bool isKerbal = !string.IsNullOrEmpty(rec.EvaCrewName);
                    VesselIdentity.Identity ship;
                    var link = new FlightLink
                    {
                        RecordingId = rec.RecordingId,
                        CraftKind = isKerbal ? FlightKind.Kerbal : rec.IsDebris ? FlightKind.Debris : FlightKind.Craft,
                        // Each time a kerbal goes out is a flight of its own; cuts of one share a chain.
                        CraftKey = isKerbal ? "kerbal " + (string.IsNullOrEmpty(rec.ChainId) ? rec.RecordingId : rec.ChainId + " " + rec.EvaCrewName)
                            : ships.TryGetIdentity(rec.RecordingId, out ship) ? ship.Key : rec.RecordingId,
                        IsLaunch = RaceExportSource.LaunchSiteOf(rec, tree, firstStarts) != null,
                        // A flight that the player switched to, or undocked with, has no such anchor.
                        IsDropped = rec.ParentAnchorRecordingId != null,
                    };
                    // A stage keeps the launch's guid at times, and is no flight of the ship all the same.
                    if (link.CraftKind == FlightKind.Debris)
                        link.CraftKey = "debris " + link.CraftKey;
                    links.Flights.Add(link);
                    flightOf[rec.RecordingId] = link;
                    recordingOf[rec.RecordingId] = rec;
                    List<string> flights;
                    if (!flightsOfShip.TryGetValue(link.CraftKey, out flights))
                        flightsOfShip[link.CraftKey] = flights = new List<string>();
                    flights.Add(rec.RecordingId);
                }
            }
        }

        /// <summary>
        /// The flight that began with the launch a ship came up with: its own first one, or that of the ship it broke off, undocked from or
        /// stepped out of. Null when the line ends before a launch.
        /// </summary>
        private string LaunchOf(string shipKey, HashSet<string> asked)
        {
            string known;
            if (launchOfShip.TryGetValue(shipKey, out known))
                return known;
            if (!asked.Add(shipKey))
                return null;
            string first = null, launch = null;
            foreach (string id in flightsOfShip[shipKey])
            {
                if (flightOf[id].IsLaunch)
                    launch = launch ?? id;
                if (first == null || recordingOf[id].StartUT < recordingOf[first].StartUT)
                    first = id;
            }
            if (launch == null)
            {
                string from = ParentOf(recordingOf[first], shipKey);
                launch = from == null ? null : LaunchOf(flightOf[from].CraftKey, asked);
            }
            return launchOfShip[shipKey] = launch;
        }

        private string ParentOf(Recording rec, string shipKey)
        {
            BranchPoint branch;
            if (rec.ParentBranchPointId != null && branchOf.TryGetValue(rec.ParentBranchPointId, out branch))
            {
                string parent = branch.ParentRecordingIds?.Find(id => flightOf.ContainsKey(id) && flightOf[id].CraftKey != shipKey);
                if (parent != null)
                    return parent;
            }
            return rec.ParentAnchorRecordingId != null && flightOf.ContainsKey(rec.ParentAnchorRecordingId)
                && flightOf[rec.ParentAnchorRecordingId].CraftKey != shipKey ? rec.ParentAnchorRecordingId : null;
        }

        private string KeyOf(string recordingId)
        {
            FlightLink link;
            return recordingId != null && flightOf.TryGetValue(recordingId, out link) ? link.CraftKey : null;
        }

        private void AddBranches(RecordingTree tree)
        {
            AddPassages(tree);
            Dictionary<string, string> partnerAt = null;
            foreach (BranchPoint branch in tree.BranchPoints ?? new List<BranchPoint>())
            {
                if (branch == null)
                    continue;
                string child = branch.ChildRecordingIds?.Find(flightOf.ContainsKey);
                if (branch.Type == BranchPointType.EVA)
                    AddExit(branch);
                else if (branch.Type == BranchPointType.Dock && child != null)
                    AddDock(tree, branch, child, partnerAt = partnerAt ?? PartnersAt(tree));
            }
        }

        /// <summary>Which ships each flight came out of. A part that a kerbal set down, or a ship that they reached into, was never on theirs.</summary>
        private void AddPassages(RecordingTree tree)
        {
            var known = new HashSet<string>(StringComparer.Ordinal);
            foreach (BranchPoint branch in tree.BranchPoints ?? new List<BranchPoint>())
            {
                if (branch == null || branch.Type == BranchPointType.GroundPartPlaced || branch.Type == BranchPointType.InventoryTransfer)
                    continue;
                foreach (string child in branch.ChildRecordingIds ?? new List<string>())
                {
                    foreach (string parent in branch.ParentRecordingIds ?? new List<string>())
                        AddPassage(parent, child, branch.UT, known);
                }
            }
            foreach (Recording rec in tree.Recordings.Values)
            {
                string from = flightOf.ContainsKey(rec.RecordingId) ? ParentOf(rec, KeyOf(rec.RecordingId)) : null;
                BranchPoint branch;
                if (from != null && !(rec.ParentBranchPointId != null && branchOf.TryGetValue(rec.ParentBranchPointId, out branch)
                    && (branch.Type == BranchPointType.GroundPartPlaced || branch.Type == BranchPointType.InventoryTransfer)))
                    AddPassage(from, rec.RecordingId, rec.StartUT, known);
            }
        }

        private void AddPassage(string from, string to, double ut, HashSet<string> known)
        {
            string key = KeyOf(from);
            if (key == null || to == null || !flightOf.ContainsKey(to) || flightOf[to].CraftKey == key || flightOf[to].CraftKind == FlightKind.Debris
                || flightOf[from].CraftKind == FlightKind.Debris || !known.Add(key + "|" + to))
                return;
            links.Passages.Add(new FlightPassage { UT = ut, FromKey = key, RecordingId = to });
        }

        private void AddExit(BranchPoint branch)
        {
            string kerbal = branch.ChildRecordingIds?.Find(id => flightOf.ContainsKey(id) && flightOf[id].CraftKind == FlightKind.Kerbal);
            string ship = KeyOf(branch.ParentRecordingIds?.Find(id => flightOf.ContainsKey(id) && flightOf[id].CraftKind == FlightKind.Craft));
            if (kerbal != null && ship != null)
                links.Exits.Add(new FlightExit { UT = branch.UT, RecordingId = kerbal, CraftKey = ship });
        }

        /// <summary>The flight of the docked ship where the dock itself does not name it: of another mission, or flown before in this one.</summary>
        private Dictionary<string, string> PartnersAt(RecordingTree tree)
        {
            var partners = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (SameTreeDockClaim claim in MissionCrossTreeDock.FindSameTreeDockClaims(tree))
                partners[claim.BranchPointId] = claim.ClaimedRecordingId;
            foreach (RecordingTree other in missions)
            {
                if (other == tree)
                    continue;
                foreach (ForeignDockLink link in MissionCrossTreeDock.FindLinks(other, new[] { tree }))
                {
                    if (!partners.ContainsKey(link.LinkId))
                        partners[link.LinkId] = link.ClaimedRecordingId;
                }
            }
            return partners;
        }

        private void AddDock(RecordingTree tree, BranchPoint branch, string child, Dictionary<string, string> partnerAt)
        {
            string merged = KeyOf(child), claimed;
            List<string> sides = (branch.ParentRecordingIds ?? new List<string>()).ConvertAll(KeyOf).FindAll(key => key != null);
            if (sides.Count < 2 && branch.Id != null && partnerAt.TryGetValue(branch.Id, out claimed) && KeyOf(claimed) != null)
                sides.Add(KeyOf(claimed));
            // The ship that goes on under its own name is the one the dock is counted for.
            string own = sides.Contains(merged) || sides.Count == 0 ? merged : sides[0];
            string other = sides.Find(key => key != own);
            bool isSelf = sides.Count > 1 && other == null;
            string launch = LaunchOf(own, new HashSet<string>(StringComparer.Ordinal));
            var dock = new FlightDock
            {
                UT = branch.UT, RecordingId = child, CraftKey = own, OtherKey = isSelf ? own : other,
                IsSameLaunch = isSelf || other != null && launch != null && LaunchOf(other, new HashSet<string>(StringComparer.Ordinal)) == launch,
            };
            links.Docks.Add(dock);
            AddGivers(tree, branch, dock);
        }

        private void AddGivers(RecordingTree tree, BranchPoint branch, FlightDock dock)
        {
            foreach (RouteConnectionWindow window in tree.Recordings.Values.SelectMany(r => r.RouteConnectionWindows ?? new List<RouteConnectionWindow>()))
            {
                if (string.IsNullOrEmpty(window?.WindowId) || Math.Abs(window.DockUT - branch.UT) > ShipFacts.SeamSeconds || links.Givers.Exists(g => g.WindowId == window.WindowId))
                    continue;
                // A window calls the ship that was flown the giver. Which of the two went on under its own name is another matter.
                string giver = GiverOf(branch, window);
                if (giver != null)
                    links.Givers.Add(new FlightGiver { WindowId = window.WindowId, CraftKey = giver, TakerKey = giver == dock.CraftKey ? dock.OtherKey : dock.CraftKey, IsSameLaunch = dock.IsSameLaunch });
            }
        }

        private string GiverOf(BranchPoint branch, RouteConnectionWindow window)
        {
            var own = new HashSet<uint>(window.TransportPartPersistentIds ?? new List<uint>());
            string best = null;
            int most = 0;
            foreach (string parent in branch.ParentRecordingIds ?? new List<string>())
            {
                if (!flightOf.ContainsKey(parent))
                    continue;
                int shared = parts[recordingOf[parent]]?.Count(own.Contains) ?? 0;
                if (shared <= most)
                    continue;
                most = shared;
                best = KeyOf(parent);
            }
            return best;
        }
    }
}
