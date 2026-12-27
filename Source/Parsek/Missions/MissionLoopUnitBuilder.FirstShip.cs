using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// Puts the ship before the station it leaves, in members sorted by their start. A mission trimmed to start at an
        /// undock has both halves start at once, and its first member is the owner: the one a watch starts the next run on
        /// (<see cref="GhostPlaybackEngine.TryGetUnitThroughLineRoot"/>) and whose laps may be changed
        /// (<see cref="BuildPhasingKnobInput"/>). By the committed list alone that is the station, whose half joins the tree
        /// first (<see cref="UndockStationHalf"/>). The order stays where nothing says which half is the station.
        /// </summary>
        private static void PutTheLeavingShipFirst(
            List<int> memberIndices, IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            RecordingTree tree, IReadOnlyList<Recording> committed, string missionName)
        {
            if (memberIndices.Count < 2)
                return;
            Recording first = committed[memberIndices[0]];
            BranchPoint undock = string.IsNullOrEmpty(first?.ParentBranchPointId) ? null : tree?.BranchPoints?.Find(
                b => b != null && b.Type == BranchPointType.Undock && string.Equals(b.Id, first.ParentBranchPointId, StringComparison.Ordinal));
            if (undock == null)
                return;
            for (int i = 1; i < memberIndices.Count
                && windows[memberIndices[i]].StartUT - windows[memberIndices[0]].StartUT <= LoopTiming.BoundaryEpsilon; i++)
            {
                Recording other = committed[memberIndices[i]];
                if (other == null || other.IsDebris || !string.Equals(other.ParentBranchPointId, undock.Id, StringComparison.Ordinal))
                    continue;
                UndockStationHalf.Decision half = UndockStationHalf.DecideRecorded(tree, undock, other, first);
                if (half.Rule == UndockStationHalf.RuleNone || !half.SecondIsStation)
                    return;
                int ship = memberIndices[i];
                memberIndices.RemoveAt(i);
                memberIndices.Insert(0, ship);
                if (!SuppressLogging)
                    ParsekLog.Verbose("Mission",
                        $"MissionLoopUnit: mission='{missionName}' starts at the undock ut={undock.UT.ToString("F1", CultureInfo.InvariantCulture)}: " +
                        $"timed by the ship '{other.VesselName}' index={ship} and not by the station '{first.VesselName}' it leaves, rule={half.Rule}");
                return;
            }
        }
    }
}
