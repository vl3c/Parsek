using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The Missions tab's intervals of a mission with merged Re-Flies
    /// (<see cref="MissionCountingFlight.RowRoots"/>): the raw composition with the replaced
    /// attempt's intervals taken out and the new attempt's put behind what it flies on from.
    ///
    /// It works on the finished raw nodes instead of building a composition of the counting legs,
    /// because the interval keys count a run's separations: without the replaced attempt's own, a
    /// later interval would get another number than the one a mission stored. Pure.
    /// </summary>
    internal sealed class MissionCountingRows
    {
        private const double EdgeEpsilonSeconds = 1e-6;

        private readonly MissionCountingFlight flight;
        private readonly Dictionary<string, MissionCompositionNode> rawRootByOwner =
            new Dictionary<string, MissionCompositionNode>(StringComparer.Ordinal);
        private readonly HashSet<string> placedForks = new HashSet<string>(StringComparer.Ordinal);
        private List<MissionCompositionNode> countingRoots;

        internal MissionCountingRows(MissionCountingFlight flight)
        {
            this.flight = flight;
        }

        internal List<MissionCompositionNode> Build(List<MissionCompositionNode> rawRoots)
        {
            var hosted = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rawRoots.Count; i++)
            {
                if (rawRoots[i]?.OwnerHeadId != null)
                    rawRootByOwner[rawRoots[i].OwnerHeadId] = rawRoots[i];
                CollectRunLegs(rawRoots[i], hosted);
            }
            var forks = new HashSet<string>(StringComparer.Ordinal);
            foreach (MissionReflight r in flight.Reflights)
                if (hosted.Contains(r.ReplacedLegId))
                    forks.Add(r.ForkHeadId);

            var roots = new List<MissionCompositionNode>();
            for (int i = 0; i < rawRoots.Count; i++)
                if (rawRoots[i] != null && !forks.Contains(rawRoots[i].OwnerHeadId ?? ""))
                    roots.AddRange(ConvertRun(rawRoots[i]));
            // A new attempt whose place was not found stays in view as its own row.
            for (int i = 0; i < rawRoots.Count; i++)
                if (rawRoots[i] != null && forks.Contains(rawRoots[i].OwnerHeadId ?? "")
                    && !placedForks.Contains(rawRoots[i].OwnerHeadId))
                    roots.AddRange(ConvertRun(rawRoots[i]));
            return roots;
        }

        private static void CollectRunLegs(MissionCompositionNode node, HashSet<string> into)
        {
            if (node == null)
                return;
            if (node.RunLegIds != null)
                into.UnionWith(node.RunLegIds);
            foreach (MissionCompositionNode child in node.Children)
                CollectRunLegs(child, into);
        }

        // One vessel's run: its head first, when any of it is shown, then whatever else has to hang
        // where the run hung (what left a run that is gone altogether).
        private List<MissionCompositionNode> ConvertRun(MissionCompositionNode rawHead)
        {
            string owner = rawHead.OwnerHeadId;
            double cutUT = FirstReplacedStartUT(rawHead.RunLegIds, out string lastKeptId);
            MissionReflight reflight = EarliestReflightIn(rawHead.RunLegIds);

            var shown = new List<MissionCompositionNode>();
            var goneChildren = new List<MissionCompositionNode>();
            var keptAfter = new List<MissionCompositionNode>();
            for (MissionCompositionNode raw = rawHead; raw != null; raw = NextOf(raw, owner))
            {
                MissionCompositionNode next = NextOf(raw, owner);
                bool isShown = double.IsPositiveInfinity(cutUT)
                    || lastKeptId != null && raw.StartUT < cutUT - EdgeEpsilonSeconds;
                bool isCut = isShown && raw.EndUT > cutUT + EdgeEpsilonSeconds;
                MissionCompositionNode node = null;
                if (isShown || OverlapsKeptAfter(rawHead.RunLegIds, raw, cutUT))
                {
                    node = CopyOf(raw);
                    (isShown ? shown : keptAfter).Add(node);
                    if (isCut)
                    {
                        node.EndUT = cutUT;
                        node.RecordedEndUT = Math.Min(raw.TimingEndUT, cutUT);
                        node.EndEvent = null;
                        node.CompositionLabel = CountingLabelAt(owner, (node.StartUT + node.EndUT) / 2.0)
                            ?? node.CompositionLabel;
                    }
                }
                foreach (MissionCompositionNode child in raw.Children)
                {
                    if (ReferenceEquals(child, next))
                        continue;
                    if (child.IsAtom || !child.IsSelectable)
                    {
                        if (node != null && !isCut)
                            node.Children.Add(child);
                        continue;
                    }
                    (node != null ? node.Children : goneChildren).AddRange(ConvertRun(child));
                }
            }

            MissionCompositionNode lastShown = shown.Count > 0 ? shown[shown.Count - 1] : null;
            List<MissionCompositionNode> fork = null;
            if (reflight != null && rawRootByOwner.TryGetValue(reflight.ForkHeadId, out MissionCompositionNode rawFork)
                && placedForks.Add(reflight.ForkHeadId))
                fork = ConvertRun(rawFork);
            if (fork != null && fork.Count > 0)
            {
                PlaceFork(rawHead, shown, fork[0]);
                goneChildren.AddRange(fork.GetRange(1, fork.Count - 1));
            }
            else if (lastShown != null && lastShown.EndEvent == null)
            {
                MissionLeg last = null;
                if (lastKeptId != null)
                    flight.RawStructure.LegsById.TryGetValue(lastKeptId, out last);
                lastShown.EndEvent = MissionCompositionBuilder.TerminalName(last?.TerminalStateValue, last?.EndsEscaping == true);
            }
            Chain(shown);
            if (keptAfter.Count > 0)
            {
                // The run went on in a leg that still counts after a replaced one (another vessel
                // it had docked with): that part is a vessel of its own now.
                foreach (MissionCompositionNode node in keptAfter)
                    node.OwnerHeadId = keptAfter[0].HeadLegId;
                Chain(keptAfter);
                goneChildren.Add(keptAfter[0]);
            }

            if (shown.Count == 0)
                return goneChildren;
            (lastShown ?? shown[0]).Children.AddRange(goneChildren);
            return new List<MissionCompositionNode> { shown[0] };
        }

        // The new attempt's intervals behind the shown ones, in the same row. With none shown it
        // takes the replaced vessel's place, keeping the event that began it.
        private static void PlaceFork(
            MissionCompositionNode rawHead, List<MissionCompositionNode> shown, MissionCompositionNode fork)
        {
            string forkOwner = fork.OwnerHeadId;
            if (shown.Count == 0)
            {
                fork.StartEvent = rawHead.StartEvent;
                fork.IsJoinedVessel = rawHead.IsJoinedVessel;
                fork.FlownAgain = true;
            }
            else
            {
                MissionCompositionNode last = shown[shown.Count - 1];
                if (string.IsNullOrEmpty(last.EndEvent))
                    last.EndEvent = MissionCountingFlight.FlownAgainText;
                else
                    fork.FlownAgain = true;
                fork.StartEvent = last.EndEvent;
            }
            string owner = shown.Count > 0 ? rawHead.OwnerHeadId : forkOwner;
            for (MissionCompositionNode node = fork; node != null;)
            {
                MissionCompositionNode next = NextOf(node, forkOwner);
                node.OwnerHeadId = owner;
                shown.Add(node);
                node = next;
            }
        }

        private static void Chain(List<MissionCompositionNode> run)
        {
            for (int i = 0; i + 1 < run.Count; i++)
                if (!run[i].Children.Contains(run[i + 1]))
                    run[i].Children.Insert(0, run[i + 1]);
        }

        private static MissionCompositionNode NextOf(MissionCompositionNode node, string owner)
        {
            foreach (MissionCompositionNode child in node.Children)
                if (child != null && !child.IsAtom && child.IsSelectable
                    && string.Equals(child.OwnerHeadId, owner, StringComparison.Ordinal))
                    return child;
            return null;
        }

        // The start of the run's first replaced leg, +infinity when none is, and the last kept leg
        // before it (null when the run starts replaced).
        private double FirstReplacedStartUT(IReadOnlyList<string> runLegIds, out string lastKeptId)
        {
            lastKeptId = null;
            for (int i = 0; runLegIds != null && i < runLegIds.Count; i++)
            {
                if (flight.ReplacedIds.Contains(runLegIds[i]))
                    return flight.RawStructure.LegsById.TryGetValue(runLegIds[i], out MissionLeg leg)
                        ? leg.StartUT : double.PositiveInfinity;
                lastKeptId = runLegIds[i];
            }
            return double.PositiveInfinity;
        }

        private bool OverlapsKeptAfter(IReadOnlyList<string> runLegIds, MissionCompositionNode node, double cutUT)
        {
            for (int i = 0; runLegIds != null && i < runLegIds.Count; i++)
                if (!flight.ReplacedIds.Contains(runLegIds[i])
                    && flight.RawStructure.LegsById.TryGetValue(runLegIds[i], out MissionLeg leg)
                    && leg.StartUT >= cutUT
                    && leg.StartUT < node.EndUT - EdgeEpsilonSeconds && leg.EndUT > node.StartUT + EdgeEpsilonSeconds)
                    return true;
            return false;
        }

        private MissionReflight EarliestReflightIn(IReadOnlyList<string> runLegIds)
        {
            var run = new HashSet<string>(runLegIds ?? new string[0], StringComparer.Ordinal);
            MissionReflight earliest = null;
            foreach (MissionReflight r in flight.Reflights)
                if (run.Contains(r.ReplacedLegId) && (earliest == null || r.UT < earliest.UT))
                    earliest = r;
            return earliest;
        }

        // The label the counting legs give the vessel then: the raw one counts a kerbal who left
        // only in the replaced attempt as gone.
        private string CountingLabelAt(string owner, double ut)
        {
            if (countingRoots == null)
            {
                bool prev = MissionCompositionBuilder.SuppressLogging;
                MissionCompositionBuilder.SuppressLogging = true;
                try
                {
                    countingRoots = MissionCompositionBuilder.Build(flight.Structure);
                }
                finally
                {
                    MissionCompositionBuilder.SuppressLogging = prev;
                }
            }
            foreach (MissionCompositionNode root in countingRoots)
            {
                string label = LabelAt(root, owner, ut);
                if (label != null)
                    return label;
            }
            return null;
        }

        private static string LabelAt(MissionCompositionNode node, string owner, double ut)
        {
            if (node.IsSelectable && string.Equals(node.OwnerHeadId, owner, StringComparison.Ordinal)
                && ut >= node.StartUT && ut <= node.EndUT)
                return node.CompositionLabel;
            foreach (MissionCompositionNode child in node.Children)
            {
                string label = LabelAt(child, owner, ut);
                if (label != null)
                    return label;
            }
            return null;
        }

        private static MissionCompositionNode CopyOf(MissionCompositionNode node)
            => new MissionCompositionNode
            {
                HeadLegId = node.HeadLegId,
                VesselName = node.VesselName,
                CompositionLabel = node.CompositionLabel,
                StartUT = node.StartUT,
                EndUT = node.EndUT,
                RecordedEndUT = node.RecordedEndUT,
                StartEvent = node.StartEvent,
                EndEvent = node.EndEvent,
                IsLeaf = node.IsLeaf,
                IsAtom = node.IsAtom,
                IsPerson = node.IsPerson,
                OwnerHeadId = node.OwnerHeadId,
                RunLegIds = node.RunLegIds,
                IsSelectable = node.IsSelectable,
                IsJoinedVessel = node.IsJoinedVessel,
                FlownAgain = node.FlownAgain,
            };
    }
}
