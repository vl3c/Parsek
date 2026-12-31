using System;
using System.Collections.Generic;

namespace Parsek
{
    // What the scenes drew each looped mission or route by before its units are built anew: a ship that is on its way then goes
    // over to its new path from there (IPathCrossOvers).
    internal static partial class MissionLoopUnitBuilder
    {
        private sealed class DrawnBy
        {
            internal GhostPlaybackLogic.LoopUnitSet Units;
            internal IReadOnlyList<Recording> Rows;
            internal Dictionary<string, int> RowById;
        }

        private static readonly Dictionary<string, DrawnBy> drawnBy = new Dictionary<string, DrawnBy>(StringComparer.Ordinal);

        /// <summary>Every OnLoad: a load starts another timeline.</summary>
        internal static void ForgetDrawnUnits() => drawnBy.Clear();

        // By recording id, until the first build that has the recording takes it up.
        private static readonly Dictionary<string, ConfigNode> savedCrossOvers = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
        private const string CrossOverNode = "GOES_OVER";

        private static void SaveCrossOvers(ConfigNode parent, double nowUT)
        {
            var written = new HashSet<string>(savedCrossOvers.Keys, StringComparer.Ordinal);
            foreach (ConfigNode waiting in savedCrossOvers.Values)
                parent.AddNode(waiting.CreateCopy());
            foreach (DrawnBy by in drawnBy.Values)
                foreach (ConfigNode node in by.Units.BesideStations?.SaveCrossOvers(parent, CrossOverNode, written) ?? new List<ConfigNode>())
                    NoteSavedAt(node, nowUT);
        }

        private static void LoadCrossOvers(ConfigNode parent)
        {
            savedCrossOvers.Clear();
            foreach (ConfigNode node in parent?.GetNodes(CrossOverNode) ?? new ConfigNode[0])
                if (!string.IsNullOrEmpty(node.GetValue("recording")))
                    savedCrossOvers[node.GetValue("recording")] = node.CreateCopy();
        }

        private static void LetShipsGoOver(
            GhostPlaybackLogic.LoopUnitSet units, List<KeyValuePair<Mission, GhostPlaybackLogic.LoopUnit>> built,
            IReadOnlyList<Recording> rows, double nowUT)
        {
            IPathCrossOvers ways = units.BesideStations;
            if (ways == null || !(nowUT > 0.0))
                return;
            var by = new DrawnBy { Units = units, Rows = rows, RowById = new Dictionary<string, int>(StringComparer.Ordinal) };
            foreach (KeyValuePair<Mission, GhostPlaybackLogic.LoopUnit> pair in built)
            {
                var members = new List<int>(pair.Value.MemberIndices);
                foreach (GhostPlaybackLogic.LoopUnit parted in pair.Value.Parted)
                    members.AddRange(parted.MemberIndices);
                if (units.Ships != null && units.Ships.TryGet(pair.Value.OwnerIndex, out GhostPlaybackLogic.FlightShips ships))
                    for (int s = 0; s < ships.Count; s++)
                        foreach (int i in ships[s].MemberIndices)
                            if (!members.Contains(i))
                                members.Add(i);
                foreach (int i in members)
                    if (rows[i]?.RecordingId != null)
                        by.RowById[rows[i].RecordingId] = i;
                if (string.IsNullOrEmpty(pair.Key.Id))
                    continue;
                if (drawnBy.TryGetValue(pair.Key.Id, out DrawnBy before))
                    ways.GoOverFrom(
                        before.Units, before.Rows, id => before.RowById.TryGetValue(id, out int row) ? row : -1, units, members, nowUT);
                else
                    foreach (int i in members)
                        if (savedCrossOvers.Count > 0 && rows[i]?.RecordingId != null && savedCrossOvers.TryGetValue(rows[i].RecordingId, out ConfigNode saved))
                        {
                            savedCrossOvers.Remove(rows[i].RecordingId);
                            if (IsAtTheSavedTime(saved, nowUT))
                                ways.TakeUpCrossOver(units, i, saved, nowUT);
                        }
                drawnBy[pair.Key.Id] = by;
            }
        }
    }
}
