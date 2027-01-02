using System;
using System.Collections.Generic;

namespace Parsek
{
    // The recordings of the ship after the one it leaves its station in: a flight is cut at its first burn, which can come within a
    // minute of the undock, and the ship goes on sliding over to its own path in those that follow.
    internal sealed partial class StationLeaveCoast
    {
        /// <summary>The rest of the slide in <paramref name="row"/>, a later recording of the same ship, or null where the ship is on
        /// its own path by then, or a launch flies <paramref name="orbits"/>, others than the recorded ones turned.</summary>
        internal LaunchPathChange GoesOnIn(Recording row, List<OrbitSegment> orbits)
            => Slides && ask.StandsAtUT == 0.0 && row != null && row.StartUT < slidesUntilUT
                ? GoesOn.TryMake(this, row, orbits) : null;

        /// <summary>Whether a launch flies on <paramref name="orbits"/> what <paramref name="row"/> has recorded from its start to
        /// <paramref name="untilUT"/>, turned at most.</summary>
        internal static bool CanGoOnIn(in LeaveAsk ask, Recording row, List<OrbitSegment> orbits, double untilUT)
            => GoesOn.CanTell(ask, untilUT, row, orbits);

        private sealed class GoesOn : LaunchPathChange
        {
            private readonly StationLeaveCoast leave;
            private readonly Recording row;
            // Of the recorded path, as its own legs are.
            private readonly List<LeaveLeg> legs;

            internal List<LeaveLeg> Legs => legs;

            private GoesOn(StationLeaveCoast leave, Recording row, List<LeaveLeg> legs)
            {
                this.leave = leave;
                this.row = row;
                this.legs = legs;
            }

            internal static GoesOn TryMake(StationLeaveCoast leave, Recording row, List<OrbitSegment> orbits)
            {
                LeaveAsk ask = leave.ask;
                double until = leave.slidesUntilUT;
                if (!TryTurnOf(ask, until, row, orbits, out TrajectoryMath.AxisTurn turn))
                    return null;
                TrajectoryMath.AxisTurn back = turn.Inverse();
                var sorted = new List<OrbitSegment>(orbits ?? new List<OrbitSegment>());
                sorted.SortCounted((x, y) => x.startUT.CompareTo(y.startUT));
                List<OrbitSegment> arcs = StationApproachCoast.SlideArcs(
                    sorted, ask.EndUT, until, ask.Body.BodyName, ask.Body.GravParameter,
                    (place, ut) => Moved(ask, until, leave.wayRound, back.Rotate(place), ut));
                return TryLegs(ask, arcs, out List<LeaveLeg> legs) ? new GoesOn(leave, row, legs) : null;
            }

            private static List<ShipCoast> CoastsOf(in LeaveAsk ask, double untilUT, Recording row, List<OrbitSegment> orbits)
                => ShipCoast.ReadCoasts(orbits ?? new List<OrbitSegment>(), ask.Body.BodyName, ask.Body.GravParameter, row.StartUT, untilUT);

            internal static bool CanTell(in LeaveAsk ask, double untilUT, Recording row, List<OrbitSegment> orbits)
                => TryTurnOf(ask, untilUT, row, orbits, out _);

            // The turn a launch flies the orbits of the recording with; none where it has none.
            private static bool TryTurnOf(
                in LeaveAsk ask, double untilUT, Recording row, List<OrbitSegment> drawn, out TrajectoryMath.AxisTurn turn)
            {
                turn = NoTurn;
                if (ReferenceEquals(drawn, row.OrbitSegments))
                    return true;
                List<ShipCoast> own = CoastsOf(ask, untilUT, row, row.OrbitSegments), theirs = CoastsOf(ask, untilUT, row, drawn);
                if (own.Count == 0 || theirs.Count == 0)
                    return own.Count == theirs.Count;
                LeaveAsk of = ask;
                of.Ship = row;
                return TryTurnBetween(of, own[0], theirs[0], out turn, out _);
            }

            protected override bool MovesSamplesAlone => legs.Count == 0;

            protected override long PathKey => leave.pathKey;

            private List<OrbitSegment> ArcsOn(List<OrbitSegment> drawn)
                => TryTurnOf(leave.ask, leave.slidesUntilUT, row, drawn, out TrajectoryMath.AxisTurn turn)
                    ? legs.ConvertAll(leg => turn.Turn(BallisticExtrapolator.CreateSegmentStoredFrame(
                        leg.Orbit, leave.ask.Body.BodyName, leg.StartUT, leg.EndUT))) : new List<OrbitSegment>();

            protected override List<OrbitSegment> Changed(List<OrbitSegment> drawn)
            {
                List<OrbitSegment> arcs = ArcsOn(drawn);
                return arcs.Count == 0 ? null : AimedCoast.Replace(drawn, arcs, row.StartUT, leave.slidesUntilUT);
            }

            protected override List<OrbitSegment> OwnCoasts(List<OrbitSegment> drawn) => ArcsOn(drawn);

            protected override void Place(
                List<TrackSection> flown, List<TrajectoryPoint> flat, List<OrbitSegment> orbits,
                out List<TrackSection> sections, out List<TrajectoryPoint> points)
            {
                TrajectoryMath.AxisTurn samples = SampleTurnBetween(row.TrackSections, flown, row.StartUT, leave.slidesUntilUT, leave.ask.Body);
                List<OrbitSegment> arcs = ArcsOn(orbits);
                // The samples can be handed out turned otherwise than the orbits.
                Vector3d At(TrajectoryPoint p) => PlaceAt(p, samples);
                sections = null;
                for (int i = 0; flown != null && i < flown.Count; i++)
                {
                    TrackSection s = flown[i];
                    // Nothing it is drawn beside another ship by: the slide is over before.
                    if (s.startUT > leave.slidesUntilUT || s.referenceFrame == ReferenceFrame.Relative)
                        continue;
                    s.frames = leave.Place(s.frames, null, At) ?? s.frames;
                    if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint && s.checkpoints != null)
                        s.checkpoints = AimedCoast.Replace(s.checkpoints, arcs, s.startUT, s.endUT);
                    sections = sections ?? new List<TrackSection>(flown);
                    sections[i] = s;
                }
                points = leave.Place(flat, flown, At);
            }

            private Vector3d PlaceAt(TrajectoryPoint p, in TrajectoryMath.AxisTurn turn)
            {
                foreach (LeaveLeg leg in legs)
                    if (p.ut >= leg.StartUT - TrajectoryMath.EdgeHoleSeconds && p.ut <= leg.EndUT + TrajectoryMath.EdgeHoleSeconds)
                        return turn.Rotate(leg.Orbit.GetPositionAtUT(p.ut));
                return turn.Rotate(Moved(leave.ask, leave.slidesUntilUT, leave.wayRound, turn.Inverse().Rotate(Lift(p, leave.ask.Body)), p.ut));
            }
        }
    }
}
