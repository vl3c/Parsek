using System;
using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // A ship that slides over to its own path after an undock goes on doing so in its next recordings: a flight is cut at its first
    // burn, and that may come within a minute (StationLeaveCoast.GoesOnIn).
    internal sealed partial class BesideStationPaths
    {
        // It is on its own path again before it comes lower than this share of the station's height, or this height: what is
        // left is a landing, or the last of the way through the air.
        private const double LowestSlideShare = 0.25, LowestSlideMeters = 20000.0;
        private const int MostLaterRows = 8, HeightSteps = 100;

        private struct LaterRow
        {
            internal Recording Rec;
            internal List<OrbitSegment> Orbits;
        }

        private readonly Dictionary<string, (int[] members, int leaves)> leavesBefore = new Dictionary<string, (int[] members, int leaves)>(StringComparer.Ordinal);

        /// <summary>Whether row <paramref name="index"/> follows, in the same ship's flight, one that starts beside a station, so that
        /// it may begin on the slide from there.</summary>
        internal bool GoesOnFromAStation(in GhostPlaybackLogic.LoopUnit unit, int index) => LeavesBefore(unit, index) >= 0;

        // The row the ship of row `index` left a station in, -1 for none.
        private int LeavesBefore(in GhostPlaybackLogic.LoopUnit unit, int index)
        {
            string id = rows != null && index >= 0 && index < rows.Count ? rows[index]?.RecordingId : null;
            if (id == null || unit.MemberIndices == null)
                return -1;
            if (leavesBefore.TryGetValue(id, out (int[] members, int leaves) known) && ReferenceEquals(known.members, unit.MemberIndices))
                return known.leaves;
            int at = LeavesAStation(index) ? -1 : NeighbourOf(unit, index, before: true);
            for (int i = 1; i < MostLaterRows && at >= 0 && !LeavesAStation(at); i++)
                at = NeighbourOf(unit, at, before: true);
            if (at >= 0 && !LeavesAStation(at))
                at = -1;
            leavesBefore[id] = (unit.MemberIndices, at);
            return at;
        }

        // The recording of the same ship that ends where this one starts, or starts where it ends; -1 for none.
        private int NeighbourOf(in GhostPlaybackLogic.LoopUnit unit, int index, bool before)
        {
            Recording rec = rows[index];
            foreach (int i in unit.MemberIndices)
            {
                Recording other = i != index && i >= 0 && i < rows.Count ? rows[i] : null;
                if (other != null && !other.IsDebris && rec.VesselPersistentId != 0 && other.VesselPersistentId == rec.VesselPersistentId
                    && Math.Abs(before ? other.EndUT - rec.StartUT : other.StartUT - rec.EndUT) <= LoopStationAnchor.RunGapToleranceSeconds
                    && (before ? other.StartUT < rec.StartUT : other.StartUT > rec.StartUT)
                    && ReferenceEquals(TreeOf((other.ShipRowOf ?? other).RecordingId), TreeOf((rec.ShipRowOf ?? rec).RecordingId)))
                    return i;
            }
            return -1;
        }

        // The rest of the slide of the launch in row `index`, null where it has none there.
        private LaunchPathChange GoesOnOf(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, double liveUT, long copyCycle)
        {
            int from = aiming ? -1 : LeavesBefore(unit, index);
            LaunchPathChange rest = null;
            return from >= 0 && AimedLeaveOf(units, from, unit, liveUT, copyCycle)?.GoesOn?.TryGetValue(rows[index].RecordingId, out rest) == true ? rest : null;
        }

        private static Dictionary<string, LaunchPathChange> GoesOnIn(StationLeaveCoast coast, List<LaterRow> later)
        {
            Dictionary<string, LaunchPathChange> by = null;
            for (int i = 0; coast != null && later != null && i < later.Count; i++)
            {
                LaunchPathChange rest = coast.GoesOnIn(later[i].Rec, later[i].Orbits);
                if (rest == null)
                    break;
                (by = by ?? new Dictionary<string, LaunchPathChange>(StringComparer.Ordinal))[later[i].Rec.RecordingId] = rest;
            }
            return by;
        }

        // The recordings after the one it leaves in that a slide of this launch may go on in, and until when it may, in `ask`. It ends
        // before a wait, before something leaves the ship or is beside it, before another body and well above the ground.
        private List<LaterRow> LaterRows(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, long cycle, double offset, double gap,
            ref StationLeaveCoast.LeaveAsk ask)
        {
            double wantedUT = ask.EndUT + StationApproachCoast.SlideSecondsFor(gap), untilUT = ask.UntilUT;
            double lowest = Math.Min(LowestSlideMeters, LowestSlideShare * (ask.Then.GetPositionAtUT(ask.EndUT).magnitude - ask.Body.Radius));
            untilUT = UntilLow(ask.Ship, ask.Orbits, ask.EndUT, untilUT, lowest, ask);
            var later = new List<LaterRow>();
            if (untilUT < ask.UntilUT || untilUT >= wantedUT || untilUT < ask.Ship.EndUT || PartsAtItsEnd(rows[index]))
            {
                ask.SlidesUntilUT = untilUT;
                return later;
            }
            for (int at = NeighbourOf(unit, index, before: false); at >= 0 && later.Count < MostLaterRows && untilUT < wantedUT;
                at = NeighbourOf(unit, at, before: false))
            {
                Recording rec = rows[at];
                if (LeavesAStation(at))
                    break;
                double endUT = Math.Min(rec.EndUT, FirstPartingUT(rec, rec.StartUT));
                List<OrbitSegment> orbits = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                    at, rec.RecordingId, rec.OrbitSegments, rec.StartUT + SameClockSeconds + offset, units, out _, cycle);
                endUT = UntilLow(rec, orbits, rec.StartUT, endUT, lowest, ask);
                if (!(endUT > rec.StartUT) || !StationLeaveCoast.CanGoOnIn(ask, rec, orbits, endUT))
                    break;
                later.Add(new LaterRow { Rec = rec, Orbits = orbits });
                untilUT = endUT;
                if (endUT < rec.EndUT || PartsAtItsEnd(rec))
                    break;
            }
            ask.SlidesUntilUT = later.Count == 0 ? untilUT
                : Math.Max(ask.UntilUT, LastOnTheClock(unit, cycle, ask.EndUT, offset, Math.Min(untilUT, wantedUT)));
            return later;
        }

        // An undock ends the recording of the two together: what it lets go starts on the recorded path, and so must the ship.
        private bool PartsAtItsEnd(Recording rec)
        {
            Recording of = rec.ShipRowOf ?? rec;
            List<BranchPoint> branches = TreeOf(of.RecordingId)?.BranchPoints;
            for (int i = 0; branches != null && i < branches.Count; i++)
                if (branches[i].Type != BranchPointType.VesselSwitchContinuation && branches[i].ParentRecordingIds?.Contains(of.RecordingId) == true
                    && Math.Abs(branches[i].UT - of.EndUT) <= LoopStationAnchor.RunGapToleranceSeconds)
                    return true;
            return false;
        }

        // The last recorded time up to untilUT at which the ship is still round the body and no lower than that.
        private static double UntilLow(
            Recording rec, List<OrbitSegment> orbits, double fromUT, double untilUT, double lowest, in StationLeaveCoast.LeaveAsk ask)
        {
            double until = untilUT;
            foreach (OrbitSegment s in orbits ?? new List<OrbitSegment>())
            {
                double from = Math.Max(fromUT, s.startUT), to = Math.Min(s.endUT, until);
                if (!(to > from))
                    continue;
                if (!string.Equals(s.bodyName, ask.Body.BodyName, StringComparison.Ordinal))
                    until = from;
                else if (s.semiMajorAxis * (1.0 - s.eccentricity) < ask.Body.Radius + lowest
                    && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, ask.Body.GravParameter, out TwoBodyOrbit orbit))
                    for (int i = 0; i <= HeightSteps; i++)
                        if (orbit.GetPositionAtUT(from + (to - from) * i / HeightSteps).magnitude < ask.Body.Radius + lowest)
                        {
                            until = from + (to - from) * Math.Max(0, i - 1) / HeightSteps;
                            break;
                        }
            }
            foreach (TrackSection s in rec.TrackSections ?? new List<TrackSection>())
                if (s.referenceFrame == ReferenceFrame.Absolute && s.frames != null && s.startUT < until && s.endUT > fromUT)
                    foreach (TrajectoryPoint p in s.frames)
                        if (p.ut >= fromUT && p.ut < until
                            && (p.altitude < lowest || !string.Equals(p.bodyName, ask.Body.BodyName, StringComparison.Ordinal)))
                            until = p.ut;
            return until;
        }
    }
}
