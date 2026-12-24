using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // The laps a launch may change when the mission draws several ships at once (LapsBesideOtherShips).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The waiting laps in <paramref name="orbits"/>, flown by the ship of row <paramref name="ownIndex"/>,
        /// that every other drawn ship lets a launch leave out or add. Pure apart from the log.
        /// </summary>
        private static List<ReaimLoiterCompressor.LoiterRun> LapsEveryShipLetsChange(
            in LaunchPlanRequest request, int ownIndex, IReadOnlyList<OrbitSegment> orbits)
        {
            List<ReaimLoiterCompressor.LoiterRun> runs =
                ReaimLoiterCompressor.DetectRuns(orbits, request.Bodies.GravParameter);
            if (runs.Count == 0 || request.Settings.FollowsEarlierRules || request.MemberWindowByIndex == null)
                return runs;
            IReadOnlyList<Recording> committed = request.Committed;
            Recording ship = committed[ownIndex];
            var own = new HashSet<int>();
            foreach (int row in request.MemberIndices)
                if (row >= 0 && row < committed.Count && committed[row] != null
                    && (row == ownIndex || VesselLaunchIdentity.RecordingsShareLaunch(ship, committed[row])
                        || MissionStayCuts.KeyOf(ship) == MissionStayCuts.KeyOf(committed[row])))
                    own.Add(row);
            var notes = SuppressLogging ? null : new List<string>();
            List<ReaimLoiterCompressor.LoiterRun> free = LapsBesideOtherShips.Read(
                    committed, request.MemberWindowByIndex, own, request.Tree?.BranchPoints, request.Bodies.GravParameter)
                .FreeParts(runs, orbits, notes);
            if (notes != null && notes.Count > 0)
                ParsekLog.VerboseRateLimited("Mission", "laps-beside-ships|" + request.Mission.Id,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' {string.Join(", ", notes)}", 60.0);
            return free;
        }

        /// <summary>Leaves out all but one lap of every run. Pure.</summary>
        private static List<GhostPlaybackLogic.LoopCut> KeepOneLapEach(List<ReaimLoiterCompressor.LoiterRun> runs)
            => BuildLaunchSideKeepOneCuts(runs, double.PositiveInfinity);
    }
}
