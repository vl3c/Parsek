using System.Collections.Generic;

namespace Parsek
{
    // A ship that was on its way when its station was pushed goes over to its new path (PathCrossOver, route-and-loop-rules.md
    // section 6). Its owner sees it on arcs between the two paths, and they are told as orbits of that launch alone.
    internal sealed partial class LaunchStretchReader
    {
        // Less is not told: a station moves its ships by as much whenever a visit shakes it, and each of those would write the loop anew.
        private const double ToldMeters = 200.0;

        private readonly Dictionary<int, PathCrossOver> crossOvers = new Dictionary<int, PathCrossOver>();

        private PathCrossOver CrossOverOf(int index)
        {
            if (crossOvers.TryGetValue(index, out PathCrossOver known))
                return known;
            PathCrossOver over = GhostPlaybackLogic.UnitMemberOverlaps(unit) ? null : units.BesideStations?.CrossOverOf(index, unit.Launches.LaunchUT(launch));
            return crossOvers[index] = over?.GapMeters > ToldMeters ? over : null;
        }

        private void AddCrossOver(int index, List<double> changes)
        {
            PathCrossOver over = CrossOverOf(index);
            if (over == null)
                return;
            changes.AddRange(over.Changes());
            changes.Sort();
        }

        // Its samples are moved with it, which another game cannot do: there it is on the arc.
        private void LookWhereItGoesOver(int index, IPlaybackTrajectory without, double at, ref ShownAt look)
        {
            if (refusal != null || look.On.HasValue || look.AtStation != null)
                return;
            OrbitSegment? arc = CrossOverOf(index)?.OrbitAt(without.OrbitSegments, at);
            if (arc.HasValue && look.Tilt.HasValue)
                arc = look.Tilt.Value.Turn(arc.Value);
            look.On = arc;
        }
    }
}
