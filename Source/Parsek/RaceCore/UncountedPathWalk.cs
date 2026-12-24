using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>A part of a recording's vessel, or one stowed in it, and from when.</summary>
    internal struct PathPart
    {
        /// <summary>As the game or a snapshot writes it (<see cref="UncountedParts.NameOf"/>).</summary>
        internal string Name;
        internal double FromUT;
        /// <summary>It carries stock's <c>LaunchClamp</c>: it stays on the ground.</summary>
        internal bool IsClamp;
    }

    /// <summary>
    /// One recording of a mission as <see cref="UncountedPathWalk"/> sees it: this module may not name a
    /// recording, and a rival's mission is none of this game's.
    /// </summary>
    internal sealed class PathNode
    {
        internal string Id;
        /// <summary>With the branch and a number that is not negative, its place in a chain; null when in none.</summary>
        internal string ChainId;
        internal int ChainBranch;
        internal int ChainIndex = -1;
        /// <summary>Its vessel's launch, null when not known, and the craft's own id, 0 when not known.</summary>
        internal string VesselGuid;
        internal uint VesselPid;
        /// <summary>The recordings the branch point it begins at names as parents; null at a launch.</summary>
        internal IReadOnlyList<string> ParentIds;
        /// <summary>That branch point's date.</summary>
        internal double ParentUT;
        internal readonly List<PathPart> Parts = new List<PathPart>();
        /// <summary>The parts whose values were found not to be the race's, each from the first date.</summary>
        internal readonly List<PathPart> Changed = new List<PathPart>();
    }

    /// <summary>
    /// The parts that keep a recording's dates from scoring (design 7.12): those outside the race's counted
    /// sets and those with changed values that were on the way to its vessel. The way is the recording, the
    /// ones before it in its chain and its ancestors through every branch point, each only up to that branch
    /// point: what a ship took on after a stage left it was never the stage's. At a merge it goes on up the
    /// vessel that is still there afterwards.
    ///
    /// <para>One of these serves one race, because it keeps what it was told of each part name.</para>
    /// </summary>
    internal sealed class UncountedPathWalk
    {
        /// <summary>The <see cref="StandingMark.MarkKind"/> of a part outside the race's part sets, and of a
        /// counted one with changed values.</summary>
        internal const string WhyOutside = "outside";
        internal const string WhyChanged = "changed";

        /// <summary>
        /// So many parts are listed for a recording, the earliest: the first date decides what scores. Each
        /// recording of a ship repeats its list, and a standing has room for only so many rows
        /// (<see cref="StandingCodec.MaxRows"/>).
        /// </summary>
        internal const int MostListed = 4;

        /// <summary>More than the parts of any install.</summary>
        private const int MostNamesKept = 20000;

        private readonly Dictionary<string, StandingMark> noMarks = new Dictionary<string, StandingMark>();
        private readonly HashSet<string> noNames = new HashSet<string>();
        private readonly RaceContentTable table;
        private readonly ICollection<string> partSets;
        private readonly Dictionary<string, bool> outsideByName = new Dictionary<string, bool>(StringComparer.Ordinal);

        internal UncountedPathWalk(RaceContentTable table, ICollection<string> partSets)
        {
            this.table = table;
            this.partSets = partSets;
        }

        /// <summary>Whether a part of this name is outside the race's part sets (<see cref="UncountedParts.Classify"/>).</summary>
        internal bool IsOutside(string name)
        {
            bool outside;
            if (string.IsNullOrEmpty(name))
                return false;
            if (outsideByName.TryGetValue(name, out outside))
                return outside;
            // A rival's files can hold any number of names, and no two alike.
            if (outsideByName.Count >= MostNamesKept)
                outsideByName.Clear();
            List<FlownPart> uncounted;
            UncountedParts.Classify(new[] { new FlownPart { Name = name } }, table, partSets, noNames, out uncounted, out _);
            return outsideByName[name] = uncounted.Count > 0;
        }

        /// <summary>
        /// By recording id, one mark per part name at its earliest date on the way, ordered by date and name, and
        /// the first <see cref="MostListed"/> of them. A recording with none is not in it. A parent that is not among <paramref name="nodes"/> is passed
        /// over, and so is one that is its own ancestor.
        /// </summary>
        internal Dictionary<string, List<StandingMark>> Run(IEnumerable<PathNode> nodes)
        {
            // In one order, whatever order they come in: at a cycle it decides where the way ends.
            var ordered = new List<PathNode>(nodes);
            ordered.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            var byId = new Dictionary<string, PathNode>(StringComparer.Ordinal);
            foreach (PathNode node in ordered)
                byId[node.Id] = node;
            Dictionary<PathNode, PathNode> before = ChainPredecessors(ordered);

            // Each recording once, its sources first. A stack of its own and no recursion: a chain can be
            // thousands long.
            var marks = new Dictionary<PathNode, Dictionary<string, StandingMark>>();
            var open = new HashSet<PathNode>();
            var left = new Stack<PathNode>(ordered);
            while (left.Count > 0)
            {
                PathNode node = left.Peek();
                if (!marks.ContainsKey(node) && open.Add(node))
                {
                    foreach (Source source in SourcesOf(node, before, byId))
                    {
                        if (!marks.ContainsKey(source.Node) && !open.Contains(source.Node))
                            left.Push(source.Node);
                    }
                    continue;
                }
                left.Pop();
                if (!marks.ContainsKey(node))
                    marks[node] = MarksOf(node, SourcesOf(node, before, byId), marks);
            }

            var result = new Dictionary<string, List<StandingMark>>(StringComparer.Ordinal);
            foreach (PathNode node in ordered)
            {
                if (marks[node].Count == 0)
                    continue;
                var rows = new List<StandingMark>(marks[node].Values);
                rows.Sort((a, b) =>
                {
                    int byDate = a.UT.CompareTo(b.UT);
                    return byDate != 0 ? byDate : string.CompareOrdinal(a.Detail, b.Detail);
                });
                if (rows.Count > MostListed)
                    rows.RemoveRange(MostListed, rows.Count - MostListed);
                result[node.Id] = rows;
            }
            return result;
        }

        /// <summary>
        /// Whether two recordings are of one launch: <c>VesselLaunchIdentity.RecordingsShareLaunch</c> over what
        /// a node has. Two ships of one craft file share the craft's id, so a known launch tells them apart.
        /// </summary>
        internal static bool ShareLaunch(PathNode a, PathNode b)
        {
            return a.VesselPid != 0 && a.VesselPid == b.VesselPid
                && !VesselLaunchIdentity.GuidsConclusivelyDiffer(a.VesselGuid, b.VesselGuid);
        }

        private struct Source
        {
            internal PathNode Node;
            internal double UntilUT;
        }

        private static List<Source> SourcesOf(PathNode node, Dictionary<PathNode, PathNode> before, Dictionary<string, PathNode> byId)
        {
            var sources = new List<Source>();
            PathNode predecessor;
            if (before.TryGetValue(node, out predecessor))
                sources.Add(new Source { Node = predecessor, UntilUT = double.PositiveInfinity });
            if (node.ParentIds == null)
                return sources;
            var parents = new List<PathNode>();
            foreach (string id in node.ParentIds)
            {
                PathNode parent;
                if (id != null && byId.TryGetValue(id, out parent) && !parents.Contains(parent))
                    parents.Add(parent);
            }
            // A merge. With no parent of its own launch nobody can tell which vessel is still there, so both are followed.
            if (node.ParentIds.Count > 1 && parents.Exists(p => ShareLaunch(p, node)))
                parents.RemoveAll(p => !ShareLaunch(p, node));
            foreach (PathNode parent in parents)
                sources.Add(new Source { Node = parent, UntilUT = node.ParentUT });
            return sources;
        }

        private Dictionary<string, StandingMark> MarksOf(PathNode node, List<Source> sources,
            Dictionary<PathNode, Dictionary<string, StandingMark>> done)
        {
            // The first source's own map for as long as nothing is added: most recordings have none, and those of
            // one ship have the same.
            Dictionary<string, StandingMark> found = noMarks;
            bool isOwn = false;
            foreach (Source source in sources)
            {
                Dictionary<string, StandingMark> marks;
                // Not done: the walk came through here from it, so the mission says it is its own ancestor.
                if (!done.TryGetValue(source.Node, out marks))
                    continue;
                if (found.Count == 0 && !isOwn && AllUntil(marks, source.UntilUT))
                {
                    found = marks;
                    continue;
                }
                foreach (StandingMark mark in marks.Values)
                {
                    if (mark.UT <= source.UntilUT)
                        Add(ref found, ref isOwn, mark);
                }
            }
            foreach (PathPart part in node.Parts)
            {
                if (!part.IsClamp && IsOutside(part.Name))
                    Add(ref found, ref isOwn, new StandingMark { MarkKind = WhyOutside, Detail = UncountedParts.NameOf(part.Name), UT = part.FromUT });
            }
            foreach (PathPart part in node.Changed)
            {
                if (!part.IsClamp && !string.IsNullOrEmpty(part.Name))
                    Add(ref found, ref isOwn, new StandingMark { MarkKind = WhyChanged, Detail = UncountedParts.NameOf(part.Name), UT = part.FromUT });
            }
            return found;
        }

        private static bool AllUntil(Dictionary<string, StandingMark> marks, double untilUT)
        {
            foreach (StandingMark mark in marks.Values)
            {
                if (mark.UT > untilUT)
                    return false;
            }
            return true;
        }

        private static void Add(ref Dictionary<string, StandingMark> found, ref bool isOwn, StandingMark mark)
        {
            StandingMark there;
            if (found.TryGetValue(mark.Detail, out there) && !(mark.UT < there.UT || mark.UT == there.UT
                && mark.MarkKind == WhyOutside && there.MarkKind != WhyOutside))
                return;
            if (!isOwn)
                found = new Dictionary<string, StandingMark>(found, StringComparer.Ordinal);
            isOwn = true;
            found[mark.Detail] = mark;
        }

        // The one with the highest lower number: a chain can have a hole.
        private static Dictionary<PathNode, PathNode> ChainPredecessors(List<PathNode> ordered)
        {
            var chains = new Dictionary<string, List<PathNode>>(StringComparer.Ordinal);
            foreach (PathNode node in ordered)
            {
                if (string.IsNullOrEmpty(node.ChainId) || node.ChainIndex < 0)
                    continue;
                string key = node.ChainBranch.ToString(CultureInfo.InvariantCulture) + "|" + node.ChainId;
                List<PathNode> chain;
                if (!chains.TryGetValue(key, out chain))
                    chains.Add(key, chain = new List<PathNode>());
                chain.Add(node);
            }
            var before = new Dictionary<PathNode, PathNode>();
            foreach (List<PathNode> chain in chains.Values)
            {
                chain.Sort((a, b) =>
                {
                    int byIndex = a.ChainIndex.CompareTo(b.ChainIndex);
                    return byIndex != 0 ? byIndex : string.CompareOrdinal(a.Id, b.Id);
                });
                PathNode lower = null;
                for (int i = 1; i < chain.Count; i++)
                {
                    if (chain[i].ChainIndex != chain[i - 1].ChainIndex)
                        lower = chain[i - 1];
                    if (lower != null)
                        before.Add(chain[i], lower);
                }
            }
            return before;
        }
    }
}
