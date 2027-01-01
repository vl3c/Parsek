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

        // The launch hands every recording of such a path out turned alike.
        private const double TurnedAlikeMeters = 50.0;

        private struct PathRow
        {
            internal int Index;
            // The recording as it is drawn, and until when.
            internal Recording Ship;
            internal double UntilUT;
        }

        // By row: the one the same ship goes on in, and the one it comes from. Read once for each unit, by its owner.
        private readonly Dictionary<int, int> nextRows = new Dictionary<int, int>(), rowsBefore = new Dictionary<int, int>();
        private readonly Dictionary<int, int[]> unitsLinked = new Dictionary<int, int[]>();

        private void LinkRows(in GhostPlaybackLogic.LoopUnit unit)
        {
            if (rows == null || unit.MemberIndices == null
                || (unitsLinked.TryGetValue(unit.OwnerIndex, out int[] linked) && ReferenceEquals(linked, unit.MemberIndices)))
                return;
            unitsLinked[unit.OwnerIndex] = unit.MemberIndices;
            foreach (int from in unit.MemberIndices)
            {
                Recording rec = from >= 0 && from < rows.Count ? rows[from] : null;
                if (rec == null || rec.IsDebris)
                    continue;
                bool hasTail = unit.TryGetDrawnTail(from, out _, out string nextId);
                foreach (int to in unit.MemberIndices)
                    if (to != from && to >= 0 && to < rows.Count && rows[to] != null
                        && (hasTail ? string.Equals(rows[to].RecordingId, nextId, StringComparison.Ordinal) && rows[to].StartUT >= rec.EndUT
                            : IsNeighbourOf(rec, rows[to])))
                    {
                        nextRows[from] = to;
                        rowsBefore[to] = from;
                        break;
                    }
            }
        }

        // The same ship from where the recording ends on.
        private bool IsNeighbourOf(Recording rec, Recording next)
            => !next.IsDebris && rec.VesselPersistentId != 0 && next.VesselPersistentId == rec.VesselPersistentId
                && Math.Abs(next.StartUT - rec.EndUT) <= LoopStationAnchor.RunGapToleranceSeconds && next.StartUT > rec.StartUT
                && ReferenceEquals(TreeOf((next.ShipRowOf ?? next).RecordingId), TreeOf((rec.ShipRowOf ?? rec).RecordingId));

        // The row the ship of row index goes on in with no gap between, -1 for none.
        private int NextOf(in GhostPlaybackLogic.LoopUnit unit, int index)
        {
            LinkRows(unit);
            return nextRows.TryGetValue(index, out int next) && rows[next].StartUT - rows[index].EndUT <= LoopStationAnchor.RunGapToleranceSeconds
                ? next : -1;
        }

        // The row the ship of row index comes from with no gap between, -1 for none.
        private int BeforeOf(in GhostPlaybackLogic.LoopUnit unit, int index)
        {
            LinkRows(unit);
            return rowsBefore.TryGetValue(index, out int before) && NextOf(unit, before) == index ? before : -1;
        }

        // The row the ship of row index left a station in, so that it may still be on the way from there; -1 for none.
        private int LeftInRow(in GhostPlaybackLogic.LoopUnit unit, int index)
        {
            LinkRows(unit);
            if (LeavesAStation(index))
                return -1;
            for (int i = 1; i < MostLaterRows && rowsBefore.TryGetValue(index, out int before); i++)
            {
                if (LeavesAStation(before))
                    return before;
                index = before;
            }
            return -1;
        }

        // The rest of the way over of the launch in row `index`, null where it has none there.
        private LaunchPathChange GoesOnOf(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, double liveUT, long copyCycle)
        {
            int from = aiming ? -1 : LeftInRow(unit, index);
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
            double lowest = LowestSlide(ask);
            untilUT = UntilLow(ask.Ship, ask.Orbits, ask.EndUT, untilUT, lowest, ask);
            var later = new List<LaterRow>();
            if (untilUT < ask.UntilUT || untilUT >= wantedUT || untilUT < ask.Ship.EndUT || PartsAtItsEnd(rows[index]))
            {
                ask.SlidesUntilUT = untilUT;
                return later;
            }
            for (int at = NextOf(unit, index); at >= 0 && later.Count < MostLaterRows && untilUT < wantedUT;
                at = NextOf(unit, at))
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

        private static double LowestSlide(in StationLeaveCoast.LeaveAsk ask)
            => Math.Min(LowestSlideMeters, LowestSlideShare * (ask.Then.GetPositionAtUT(ask.EndUT).magnitude - ask.Body.Radius));

        /// <summary>The path of the ship from the stretch beside the station on, over the recordings it goes on in: up to where something
        /// leaves it, it is beside another ship, or the launch has it turned another way. False when it goes on in none and is not
        /// drawn past its end.</summary>
        private bool TryReadPathOn(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, long cycle, double offset,
            ref StationLeaveCoast.LeaveAsk ask, out List<PathRow> on, out double partsUT)
        {
            LinkRows(unit);
            on = new List<PathRow>();
            partsUT = ask.EndUT;
            var recorded = new List<OrbitSegment>();
            var drawn = new List<OrbitSegment>();
            TrajectoryMath.AxisTurn? turn = null;
            bool ends = false;
            double lowest = LowestSlide(ask), slidesUntilUT = double.PositiveInfinity;
            for (int i = index; i >= 0 && on.Count < MostLaterRows; )
            {
                Recording ship = PlaybackRows.Drawn(rows[i]);
                double until = unit.TryGetDrawnTail(i, out double tailUntilUT, out _) ? tailUntilUT : rows[i].EndUT;
                List<OrbitSegment> flown = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                    i, rows[i].RecordingId, ship.OrbitSegments, Math.Max(ask.EndUT, rows[i].StartUT) + offset, units, out _, cycle);
                if (!IsTurnedAlike(ask, ship.OrbitSegments, flown, ref turn))
                    break;
                int next = nextRows.TryGetValue(i, out int then) ? then : -1;
                on.Add(new PathRow { Index = i, Ship = ship, UntilUT = until });
                recorded.AddRange(ship.OrbitSegments);
                drawn.AddRange(flown);
                double parts = FirstPartingUT(rows[i], ask.EndUT, next < 0 ? null : rows[next].RecordingId);
                partsUT = Math.Min(until, parts);
                double high = UntilLow(ship, flown, Math.Max(ask.EndUT, rows[i].StartUT), until, lowest, ask);
                if (high < until)
                    slidesUntilUT = Math.Min(slidesUntilUT, high);
                ends = next < 0 && EndsThere(unit, i, rows[i]);
                i = parts < until || PartsAtItsEnd(rows[i]) ? -1 : next;
            }
            if (on.Count == 0 || (on.Count == 1 && !(on[0].UntilUT > rows[index].EndUT)))
                return false;
            ask.Ship = on[0].Ship;
            ask.Orbits = drawn;
            ask.RecordedOrbits = recorded;
            ask.RecordedUntilUT = on[on.Count - 1].UntilUT;
            ask.EndsThere = ends;
            ask.UntilUT = LastOnTheClock(unit, cycle, ask.EndUT, offset, partsUT);
            ask.SlidesUntilUT = Math.Min(slidesUntilUT, ask.UntilUT);
            return true;
        }

        private static bool IsTurnedAlike(
            in StationLeaveCoast.LeaveAsk ask, List<OrbitSegment> recorded, List<OrbitSegment> flown, ref TrajectoryMath.AxisTurn? turn)
        {
            double mu = ask.Body.GravParameter;
            List<ShipCoast> own = ShipCoast.ReadCoasts(recorded, ask.Body.BodyName, mu, ask.EndUT, double.PositiveInfinity);
            List<ShipCoast> theirs = ShipCoast.ReadCoasts(flown, ask.Body.BodyName, mu, ask.EndUT, double.PositiveInfinity);
            if (own.Count == 0 || theirs.Count == 0)
                return own.Count == theirs.Count;
            double at = Math.Max(own[0].StartUT, theirs[0].StartUT);
            own[0].First.GetStateAtUT(at, out Vector3d p, out Vector3d v);
            theirs[0].First.GetStateAtUT(at, out Vector3d q, out Vector3d w);
            if (!turn.HasValue)
                turn = TrajectoryMath.AxisTurn.Onto(p, v, q, w);
            return (turn.Value.Rotate(p) - q).magnitude <= TurnedAlikeMeters;
        }
    }
}
