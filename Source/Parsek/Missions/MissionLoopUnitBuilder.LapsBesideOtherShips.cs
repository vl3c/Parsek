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

        /// <summary>
        /// The parking orbit before a landing on <paramref name="target"/> is re-timed as one run, but other ships
        /// may leave it in parts (<paramref name="freeLaps"/>). The part to re-time: the one with the most laps to
        /// choose from that ends before the landing, the later of two alike. The others before the landing go into
        /// <paramref name="cutsBeside"/> at one lap each, behind <paramref name="launchSideCuts"/>. An orbit no
        /// other ship cares about comes back as it is, with the launch-side cuts alone. Pure.
        /// </summary>
        private static List<ReaimLoiterCompressor.LoiterRun> PartToRetime(
            List<ReaimLoiterCompressor.LoiterRun> loiterRuns, List<ReaimLoiterCompressor.LoiterRun> freeLaps,
            List<GhostPlaybackLogic.LoopCut> launchSideCuts, IReadOnlyList<Recording> committed,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            string target, double arrivalUT, double groundUT, out List<GhostPlaybackLogic.LoopCut> cutsBeside)
        {
            cutsBeside = launchSideCuts;
            // Asked of the parts: the orbit a mother ship waits in goes on past the landing of its lander.
            if (!DestinationLoiterTrim.TrySelectDestinationRun(
                    freeLaps, target, arrivalUT, groundUT, out ReaimLoiterCompressor.LoiterRun last))
                return freeLaps;
            ReaimLoiterCompressor.LoiterRun orbit = loiterRuns.Find(run => run.StartUT <= last.StartUT && run.EndUT >= last.EndUT);
            var parts = new List<ReaimLoiterCompressor.LoiterRun>();
            foreach (ReaimLoiterCompressor.LoiterRun part in freeLaps)
                if (part.BodyName == target && part.StartUT >= orbit.StartUT && part.EndUT <= orbit.EndUT)
                    parts.Add(part);
            if (parts.Count == 1 && parts[0].StartUT == orbit.StartUT && parts[0].EndUT == orbit.EndUT)
                return freeLaps;
            const double edge = DestinationLoiterTrim.DeorbitSelectionEpsilonSeconds;
            double landingUT = groundUT;
            // A low capture burn over a body with no air counts as its ground too, and comes before the orbit.
            if (parts.Count > 0 && parts[0].EndUT > groundUT + edge)
                landingUT = FirstGroundPartFrom(committed, memberWindows, target, parts[0].StartUT);
            parts.RemoveAll(part => part.EndUT > landingUT + edge);
            int best = -1;
            for (int i = 0; i < parts.Count; i++)
                if (best < 0 || Choice(parts[i]) >= Choice(parts[best]))
                    best = i;
            if (best < 0)
                return parts;
            var retimed = new List<ReaimLoiterCompressor.LoiterRun> { parts[best] };
            parts.RemoveAt(best);
            cutsBeside = new List<GhostPlaybackLogic.LoopCut>(launchSideCuts);
            cutsBeside.AddRange(KeepOneLapEach(parts));
            return retimed;
        }

        private static long Choice(in ReaimLoiterCompressor.LoiterRun part)
            => System.Math.Min(part.WholeRevs, DestinationLoiterTrim.DefaultMaxKeepRevs);

        /// <summary>Leaves out all but one lap of every run. Pure.</summary>
        private static List<GhostPlaybackLogic.LoopCut> KeepOneLapEach(List<ReaimLoiterCompressor.LoiterRun> runs)
            => BuildLaunchSideKeepOneCuts(runs, double.PositiveInfinity);
    }
}
