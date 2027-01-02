using System;
using System.Collections.Generic;

namespace Parsek
{
    // A launch may come to its station a little early or late. The ship then flies the last part of its way faster or slower
    // (LoopStationAnchor.ComputeFrameOnAxis), and once it has arrived it comes back to its clock. What it does is told on a clock
    // of its own (LaunchShip.Hurries), on which every stretch runs as in any other launch.
    internal sealed partial class LaunchStretchReader
    {
        // Of the ship that is read now.
        private List<StationHurry> hurries;

        private double ClockUT(double ut) => ut + StationHurry.At(hurries, ut);

        private static bool IsHurried(in LoopStationApproachFrame frame)
            => frame.IsActive && Math.Abs(frame.AppliedLeftoverSeconds) > MostHurrySeconds;

        private LoopStationApproachFrame ApproachAt(int index, double ut, double loopUT)
            => GhostPlaybackEngine.ResolveStationApproachFrame(unit, index, ut, loopUT);

        private GhostPlaybackLogic.UnitMemberRenderDecision Decide(IPlaybackTrajectory rec, double ut, out double at, out long cycle)
            => GhostPlaybackLogic.DecideUnitMemberRenderAt(unit, ut, rec.StartUT, rec.EndUT, out at, out cycle, out _);

        private bool TryGetHurried(int index, double ut, double loopUT, out LoopStationApproachFrame frame)
        {
            frame = default(LoopStationApproachFrame);
            if (unit.StationApproachOf(index) == null)
                return false;
            frame = ApproachAt(index, ut, loopUT);
            return IsHurried(frame);
        }

        /// <summary>The recorded date of a ship that hurries, as the flight has it: the map moves it in steps.</summary>
        private bool TryHurriedUT(int index, Recording rec, double ut, out double at, out bool isDrawn)
        {
            at = double.NaN;
            isDrawn = false;
            if (unit.StationApproachOf(index) == null || !units.IsMember(index))
                return false;
            GhostPlaybackLogic.UnitMemberRenderDecision decision = Decide(rec, ut, out double loopUT, out long cycle);
            if (decision != GhostPlaybackLogic.UnitMemberRenderDecision.Render || cycle != launch || !TryGetHurried(index, ut, loopUT, out LoopStationApproachFrame frame))
                return false;
            at = frame.PositionUT;
            isDrawn = frame.Stretch != StationApproachStretch.Docked;
            if (frame.RampSeconds != 0.0)
                Note(frame, ut);
            return true;
        }

        private void Note(in LoopStationApproachFrame frame, double ut)
        {
            double from = ut - frame.RampSinceSeconds;
            foreach (StationHurry known in hurries)
                if (Math.Abs(known.FromUT - from) < EdgeSeconds)
                    return;
            hurries.Add(new StationHurry { Seconds = frame.RampSeconds, FromUT = from, UntilUT = from + frame.RampLastsSeconds });
            hurries.Sort((a, b) => a.FromUT.CompareTo(b.FromUT));
        }

        private readonly Dictionary<int, double> handOverEnds = new Dictionary<int, double>();

        /// <summary>When this launch's ship is wholly beside its station: a late one whose flight ends there is so earlier than
        /// the plan has it.</summary>
        private double HandOverEndUT(int index, LoopStationApproachPlan plan)
        {
            if (!handOverEnds.TryGetValue(index, out double end))
            {
                double applied = ApproachAt(index, unit.Launches.LaunchUT(launch) + EdgeSeconds, unit.SpanStartUT + EdgeSeconds).AppliedLeftoverSeconds;
                handOverEnds[index] = end = LoopStationAnchor.HandOverEndOf(plan, applied, plan.MeetingUT, plan.HandOverEndUT, plan.DockUT);
            }
            return end;
        }

        // Where its clock may change.
        private void AddApproach(int index, List<double> changes)
        {
            LoopStationApproachPlan plan = unit.StationApproachOf(index);
            if (plan == null)
                return;
            foreach (double at in new[] { plan.RampStartUT, plan.MeetingUT, HandOverEndUT(index, plan), plan.DockUT })
                if (!double.IsNaN(at))
                    changes.Add(at);
            if (TryFindAim(double.NaN, launch, out IAimedLaunch aim))
                changes.AddRange(StationApproachCoast.AimedApproach.Of(aim, ShipRowId.Recorded(rows[index].RecordingId))?.Changes() ?? new double[0]);
            changes.Sort();
        }

        // ------------------------------------------------------------------ from one station to the next

        /// <summary>Further off than this the station the ship leaves is told as another one than the real one: a ship that begins
        /// beside a station everybody sees is shown beside that one.</summary>
        private const double ElsewhereSeconds = 0.05;

        // The station as it is so many seconds later on its orbit.
        private void SetAhead(LaunchSide side, double seconds)
        {
            double wide = Math.Abs(side.StationOrbit.semiMajorAxis);
            side.StationOrbit.meanAnomalyAtEpoch += seconds * Math.Sqrt(bodies.GravParameter(side.StationOrbit.bodyName) / (wide * wide * wide));
            side.IsElsewhere = Math.Abs(seconds) > ElsewhereSeconds;
        }

        private readonly HashSet<LaunchSide> fromItsOwnPath = new HashSet<LaunchSide>();

        /// <summary>Whether a ship on its way over to one station is drawn from another one on what is its own path else. Once it
        /// is there that is no more asked.</summary>
        private bool IsComingFrom(int index, double at, LaunchSide leaves, LaunchSide to)
        {
            LoopStationApproachPlan plan = unit.StationApproachOf(index);
            if (to == leaves || !(at < HandOverEndUT(index, plan)))
                return true;
            if (leaves == null)
                fromItsOwnPath.Add(to);
            else if (to.From == null)
                to.From = leaves;
            // On its own path to where the station was before a push (AimedAt).
            if (leaves == null && to.From != null && sides.TryGetValue((index, "aimed-at"), out ReadSide aimed) && to.From == aimed.AtStation)
                return true;
            // On the path that is moved over to the station (LookWhereItArrives).
            if (leaves == null && to.From != null && waysIn.TryGetValue(index, out List<KeyValuePair<double, LaunchSide>> moved) && moved.Exists(s => s.Value == to.From))
                return true;
            return to.From == leaves && (leaves == null || (plan.Coast == null && !fromItsOwnPath.Contains(to)));
        }

        /// <summary>When the ship is where the loop's clock is at <paramref name="ut"/>.</summary>
        private double WhenItIsAt(int index, double ut)
        {
            double at = ut;
            for (int k = 0; k < 60; k++)
            {
                if (!TryHead(at, out double head) || !At(at).TryGetHurried(index, at, head, out LoopStationApproachFrame frame) || Math.Abs(ut - frame.SkewSeconds - at) < SameSeconds)
                    break;
                at = ut - frame.SkewSeconds;
            }
            return at;
        }

        // Every date of its parts, from the game's to its own.
        private void PutOnItsClock(List<ShownPart> parts)
        {
            for (int i = 0; i < hurries.Count; i++)
                if (!hurries[i].IsFlown || (i > 0 && hurries[i].FromUT < hurries[i - 1].UntilUT - EdgeSeconds))
                    refusal = refusal ?? HurriesTooMuch;
            for (int i = 0; i < parts.Count && hurries.Count > 0; i++)
            {
                ShownPart part = parts[i];
                part.FromUT = ClockUT(part.FromUT);
                part.UntilUT = ClockUT(part.UntilUT);
                part.From.UT = ClockUT(part.From.UT);
                parts[i] = part;
            }
        }
    }
}
