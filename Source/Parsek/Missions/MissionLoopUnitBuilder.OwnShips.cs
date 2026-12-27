using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // A looped flight replays every ship that came with it. The player may still have the real one, left in orbit when the
    // flight was over: it is where that ship ended, not where the loop has it now.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// <paramref name="unit"/> with the vessels a loop is drawn beside as recorded: the stations that are elsewhere
        /// (<see cref="StationsAsFlown.ReadAsRecorded"/>) and the ships of its own flight (<see cref="OwnShips"/>), wherever
        /// those are now. Not one that a run still under way on an earlier timing docks with: that run ends as it left.
        /// None for a route, which goes to the real vessels.
        /// </summary>
        private static GhostPlaybackLogic.LoopUnit WithVesselsAsRecorded(
            in GhostPlaybackLogic.LoopUnit unit, Mission mission, IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            uint[] stations = StationsAsFlown.ReadAsRecorded(mission.Id);
            RecordingTree tree = LaunchSettings.For(mission).ReadsStationsAsFlown ? trees?.FirstOrDefault(t => t != null && t.Id == mission.TreeId) : null;
            if (tree == null)
                return unit.WithVesselsAsRecorded(stations, null);
            OwnShips ships = MissionCountingFlight.Of(tree, MissionStructureBuilder.Build(tree), supersedes).OwnShips;
            HashSet<uint> own = ships.Pids();
            for (GhostPlaybackLogic.EarlierLoopRun run = unit.EarlierRun; run != null; run = run.Unit.EarlierRun)
                for (LoopStationApproachPlan dock = run.Unit.StationApproach; dock != null; dock = dock.Next)
                    own.Remove(dock.StationPid);
            if (stations != null)
                own.UnionWith(stations);
            return unit.WithVesselsAsRecorded(own.Count > 0 ? own.ToArray() : null, ships);
        }
    }
}
