using System.Collections.Generic;

namespace Parsek
{
    // The ship of a supply route that was on its way when a station was moved flies on along the path it left on, to its next dock
    // (LoopUnit.ShipOnItsWay, route-and-loop-rules.md section 6). The launches keep their times and numbers, so one launch is read
    // by two readers, each with the unit that draws the ship at that date.
    internal sealed partial class LaunchStretchReader
    {
        private LaunchStretchReader left;
        private double leftUntilUT = double.NegativeInfinity;
        // Its unit was made before a station was pushed, and the ship flies on as it left. Any other unit is made anew when a station
        // is pushed, and not for less: a station that only shook is where that unit has it.
        private bool fliesOn;

        private LaunchStretchReader At(double ut) => ut < leftUntilUT ? left : this;

        private void ReadTheWayItLeftOn()
        {
            GhostPlaybackLogic.EarlierLoopRun run = unit.EarlierRunAt(nowUT);
            if (run == null || !ReferenceEquals(run, unit.ShipOnItsWay))
                return;
            left = new LaunchStretchReader(run.Unit, units.TimedAt(nowUT), rows, bodies) { launch = launch, tree = tree, nowUT = nowUT, fliesOn = true, path = run.Unit.PathOf(launch)?.Beside(), tellsWaysOver = tellsWaysOver };
            leftUntilUT = run.UntilUT;
        }

        // The recorded dates at which something of the ship may change, on either path.
        private List<double> Changes(int index)
        {
            List<double> changes = RecordedChanges(rows[index]);
            AddApproach(index, changes);
            AddLeave(index, changes);
            AddCrossOver(index, changes);
            left?.AddApproach(index, changes);
            left?.AddLeave(index, changes);
            left?.AddCrossOver(index, changes);
            return changes;
        }

        // Each part of the clock is on one of the two paths.
        private void PartWhereItDocks(List<ClockPart> clock)
        {
            List<ClockPart> oneByOne = LapByLap(clock, p => p.FromUT < leftUntilUT && leftUntilUT < p.UntilUT);
            if (oneByOne != clock)
            {
                clock.Clear();
                clock.AddRange(oneByOne);
            }
            int i = clock.FindIndex(p => p.FromUT + EdgeSeconds < leftUntilUT && leftUntilUT < p.UntilUT - EdgeSeconds);
            if (i < 0)
                return;
            ClockPart before = clock[i], after = clock[i];
            before.UntilUT = after.FromUT = leftUntilUT;
            if (!after.Stands)
                after.HeadUT += leftUntilUT - before.FromUT;
            clock[i] = before;
            clock.Insert(i + 1, after);
        }
    }
}
