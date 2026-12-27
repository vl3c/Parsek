using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // The laps a launch may change when the mission draws several ships at once (LapsBesideOtherShips).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The waiting laps in <paramref name="orbits"/>, flown by the ship of row <paramref name="ownIndex"/>,
        /// that every other drawn ship lets a launch leave out or add. <paramref name="lapsAreSaved"/>: the launches
        /// on record were counted in laps of the first orbit, and still are (<see cref="KeepsItsLaps"/>). Pure apart from the log.
        /// </summary>
        internal static List<ReaimLoiterCompressor.LoiterRun> LapsEveryShipLetsChange(
            in LaunchPlanRequest request, int ownIndex, IReadOnlyList<OrbitSegment> orbits,
            long mostExtraLaps = MissionPeriodicity.MaxExtraLoiterRevs, bool lapsAreSaved = false)
        {
            List<ReaimLoiterCompressor.LoiterRun> runs =
                ReaimLoiterCompressor.DetectRuns(orbits, request.Bodies.GravParameter,
                    lapsAsFlown: request.Settings.CountsLapsAsFlown && !lapsAreSaved);
            LapsBesideOtherShips beside = runs.Count == 0 ? null : ShipsBeside(request, ownIndex);
            if (beside == null)
                return runs;
            var notes = SuppressLogging ? null : new List<string>();
            List<ReaimLoiterCompressor.LoiterRun> free = beside.FreeParts(runs, orbits, notes, mostExtraLaps);
            if (notes != null && notes.Count > 0)
                ParsekLog.VerboseRateLimited("Mission", "laps-beside-ships|" + request.Mission.Id,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' {string.Join(", ", notes)}", 60.0);
            return free;
        }

        // A loop between planets that ran before the rules of 1.0.7 counts its laps as it did until it is switched on again:
        // its further ships are counted from the recorded flight's launches, and a hand-over for a lap that is a hair longer
        // would lose those in the air.
        internal static bool KeepsItsLaps(in LaunchPlanRequest request)
            => !request.Settings.CountsLapsAsFlown || request.Mission.LoopRules107FromUT > request.Mission.LoopAnchorUT;

        /// <summary>
        /// The one question every place that changes a launch's clock asks: what the other drawn ships do while
        /// the ship of row <paramref name="ownIndex"/> flies extra laps, fewer laps or waits. Null when there is
        /// no other, or for a run that keeps the rules it left with. The stations the trip stops at are not
        /// asked: the launch is timed to them, and where one stands is the timing's own business. Read from
        /// the recording alone. Pure apart from the log.
        /// </summary>
        private static LapsBesideOtherShips ShipsBeside(in LaunchPlanRequest request, int ownIndex)
        {
            IReadOnlyList<Recording> committed = request.Committed;
            if (request.Settings.FollowsEarlierRules || request.MemberWindowByIndex == null
                || ownIndex < 0 || ownIndex >= (committed?.Count ?? 0) || committed[ownIndex] == null)
                return null;
            Recording ship = committed[ownIndex];
            var own = new HashSet<int>();
            foreach (int row in request.MemberIndices)
                if (row >= 0 && row < committed.Count && committed[row] != null
                    && (row == ownIndex || VesselLaunchIdentity.RecordingsShareLaunch(ship, committed[row])
                        || MissionStayCuts.KeyOf(ship) == MissionStayCuts.KeyOf(committed[row])
                        || IsTimedStation(request.Trip, committed[row])))
                    own.Add(row);
            AddOwnLegs(request, own);
            LapsBesideOtherShips beside = LapsBesideOtherShips.Read(
                committed, request.MemberWindowByIndex, own, request.Tree?.BranchPoints, request.Bodies.GravParameter);
            if (beside.Ships.Count == 0)
                return null;
            if (!SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "ships-beside|" + request.Mission.Id,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' laps of {ship.RecordingId} asked beside {beside}", 60.0);
            return beside;
        }

        // The ship under every identity a dock or an undock of its trip gave it: before the start station, as half of a
        // docked pair, and after. Whoever docks or undocks there is the ship or a station.
        private static void AddOwnLegs(in LaunchPlanRequest request, HashSet<int> own)
        {
            if (request.Trip == null || request.Tree?.BranchPoints == null)
                return;
            var ids = new HashSet<string>();
            foreach (BranchPoint bp in request.Tree.BranchPoints)
                if (bp != null && (bp.Type == BranchPointType.Dock || bp.Type == BranchPointType.Undock) && IsOfTheTrip(request.Trip, bp.UT))
                {
                    ids.UnionWith(bp.ParentRecordingIds ?? new List<string>());
                    ids.UnionWith(bp.ChildRecordingIds ?? new List<string>());
                }
            // A docked pair left alone and come back to goes on in another row.
            for (int before = -1; before != ids.Count;)
            {
                before = ids.Count;
                foreach (BranchPoint bp in request.Tree.BranchPoints)
                    if (bp?.Type == BranchPointType.VesselSwitchContinuation && bp.ParentRecordingIds != null && bp.ChildRecordingIds != null
                        && ids.Overlaps(bp.ParentRecordingIds))
                        ids.UnionWith(bp.ChildRecordingIds);
            }
            IReadOnlyList<Recording> committed = request.Committed;
            var vessels = new HashSet<string>();
            foreach (Recording rec in committed)
                if (rec != null && ids.Contains(rec.RecordingId))
                    vessels.Add(MissionStayCuts.KeyOf(rec));
            foreach (int row in request.MemberIndices)
                if (row >= 0 && row < committed.Count && committed[row] != null && vessels.Contains(MissionStayCuts.KeyOf(committed[row])))
                    own.Add(row);
        }

        private static bool IsOfTheTrip(MissionTrip trip, double ut)
        {
            bool Is(double at) => System.Math.Abs(at - ut) <= StationOriginLock.UndockMatchSeconds;
            if (Is(trip.StartDockUT) || Is(trip.StartUndockUT))
                return true;
            foreach (MissionTripStop stop in trip.Stops)
                if (Is(stop.DockUT) || Is(stop.UndockUT))
                    return true;
            return false;
        }

        private static bool IsTimedStation(MissionTrip trip, Recording rec)
        {
            if (trip == null)
                return false;
            if (trip.StartStation != null && trip.StartStation.Is(rec.VesselPersistentId, rec.RecordedVesselGuid))
                return true;
            foreach (MissionTripStop stop in trip.Stops)
                if (stop.Station != null && stop.Station.Is(rec.VesselPersistentId, rec.RecordedVesselGuid))
                    return true;
            return false;
        }

        /// <summary>
        /// The part of a docked wait whose laps a launch may change beside the other ships, the longest one;
        /// unset when none of it is. With no whole lap left in it the clock waits in its middle. Pure.
        /// </summary>
        internal static StationLadderStay StayBeside(StationLadderStay stay, LapsBesideOtherShips beside)
        {
            if (beside == null || !stay.IsSet)
                return stay;
            (double StartUT, double EndUT) longest = default;
            foreach ((double StartUT, double EndUT) part in beside.WhereToWait(stay.StartUT, stay.EndUT, stay.LapSeconds, StationLadder.MaxExtraDockedLaps))
                if (part.EndUT - part.StartUT > longest.EndUT - longest.StartUT)
                    longest = part;
            if (longest.StartUT == stay.StartUT && longest.EndUT == stay.EndUT)
                return stay;
            if (!(longest.EndUT > longest.StartUT))
                return default;
            bool couldWait = stay.RecordedLaps > 0 || stay.HoldsClock;
            stay.StartUT = longest.StartUT;
            stay.EndUT = longest.EndUT;
            stay.HoldUT = couldWait && stay.RecordedLaps == 0 ? 0.5 * (stay.StartUT + stay.EndUT) : 0.0;
            return stay;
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
