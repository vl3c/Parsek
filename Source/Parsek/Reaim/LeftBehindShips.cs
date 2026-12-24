using System.Collections.Generic;

namespace Parsek.Reaim
{
    // What the ship left behind round its launch planet: a probe in orbit, a dropped stage. Every ship of a mission has
    // the same loop clock, and the laps or turns it leaves out of the one ship's orbit are no whole laps of another's.
    internal static class LeftBehindShips
    {
        /// <summary>
        /// Lets the orbits of a ship left behind run on over the <paramref name="cuts"/> of the loop clock:
        /// an orbit flown through a cut becomes two halves that meet where the cut starts, the second read as much
        /// earlier as the cut is long, so the ship goes on from where it was. The second half takes in the later pieces of
        /// the same orbit; an orbit the ship changed to is played as recorded. <paramref name="segments"/> and the checkpoints of
        /// <paramref name="sections"/> come back as new lists when one changed, the same ones when none did. Pure.
        /// </summary>
        internal static void RunOnOverTheCuts(
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, ref List<OrbitSegment> segments, ref List<TrackSection> sections)
        {
            var one = new List<(OrbitSegment Orbit, int Section)>();
            for (int i = 0; segments != null && i < segments.Count; i++)
                one.Add((segments[i], 0));
            if (RunOn(cuts, one))
                segments = one.ConvertAll(o => o.Orbit);

            var all = new List<(OrbitSegment Orbit, int Section)>();
            for (int s = 0; sections != null && s < sections.Count; s++)
                for (int c = 0; sections[s].checkpoints != null && c < sections[s].checkpoints.Count; c++)
                    all.Add((sections[s].checkpoints[c], s));
            if (!RunOn(cuts, all))
                return;
            sections = new List<TrackSection>(sections);
            for (int s = 0; s < sections.Count; s++)
            {
                TrackSection section = sections[s];
                if (section.checkpoints == null)
                    continue;
                section.checkpoints = all.FindAll(o => o.Section == s).ConvertAll(o => o.Orbit);
                sections[s] = section;
            }
        }

        private static bool RunOn(
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, List<(OrbitSegment Orbit, int Section)> orbits)
        {
            bool changed = false;
            for (int c = 0; c < cuts.Count; c++)
            {
                GhostPlaybackLogic.LoopCut cut = cuts[c];
                int from = orbits.FindIndex(o => o.Orbit.startUT < cut.StartUT && o.Orbit.endUT >= cut.StartUT),
                    to = orbits.FindIndex(o => o.Orbit.startUT <= cut.EndUT && o.Orbit.endUT > cut.EndUT);
                if (from < 0 || to < from || !SameOrbit(orbits[from].Orbit, orbits[to].Orbit))
                    continue;
                changed = true;
                // The orbit flown before the cut goes on through all its later pieces: thousands of laps of a piece
                // recorded a hair apart would add up to a step where they meet.
                OrbitSegment on = orbits[from].Orbit;
                on.epoch += cut.LengthSeconds;
                var later = new List<(OrbitSegment Orbit, int Section)>();
                int next = to;
                for (; next < orbits.Count && SameOrbit(orbits[from].Orbit, orbits[next].Orbit); next++)
                {
                    on.startUT = next == to ? cut.StartUT : orbits[next].Orbit.startUT;
                    on.endUT = orbits[next].Orbit.endUT;
                    on.isPredicted = orbits[next].Orbit.isPredicted;
                    on.orbitalFrameRotation = orbits[next].Orbit.orbitalFrameRotation;
                    on.angularVelocity = orbits[next].Orbit.angularVelocity;
                    later.Add((on, orbits[next].Section));
                }
                orbits.RemoveRange(from + 1, next - from - 1);
                orbits.InsertRange(from + 1, later);
                // Readers that join pieces of one orbit tell the two clocks apart by this.
                for (int i = 0; i <= from; i++)
                {
                    OrbitSegment before = orbits[i].Orbit;
                    if (i == from)
                        before.endUT = cut.StartUT;
                    before.aimedClockSeconds += cut.LengthSeconds;
                    orbits[i] = (before, orbits[i].Section);
                }
            }
            return changed;
        }

        private static bool SameOrbit(in OrbitSegment a, in OrbitSegment b)
            => TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(a, b);
    }
}
